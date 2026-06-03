using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PCB_Detection_WPF.Services
{
    public class TrainingService : ITrainingService
    {
        private bool _isTraining = false;
        private Process? _pythonProcess;
        private volatile bool _pausedByUser;
        private readonly ModelDatabaseService _modelDatabase;
        private readonly object _metricsLock = new();
        private CompleteTrainingMetrics? _completeMetrics;

        public TrainingService()
        {
            _modelDatabase = new ModelDatabaseService();
        }

        public event EventHandler<TrainingProgressEventArgs>? TrainingProgressChanged;

        /// <summary>
        /// Ultralytics 在 run 目录已存在时会使用 train_yolov8n-2、-3 等后缀；检查点可能在任一目录下。
        /// 优先返回固定路径 train_{weightsName}/weights/last.pt（若存在），否则取匹配前缀的最新 last.pt。
        /// </summary>
        public static string GetLastCheckpointPath(string outputPath, string? uiModelType)
        {
            string weightsName = MapUltralyticsWeightsName(uiModelType);
            string canonical = Path.Combine(outputPath, $"train_{weightsName}", "weights", "last.pt");
            if (File.Exists(canonical))
                return canonical;

            string? found = FindLatestLastPt(outputPath, weightsName);
            return found ?? canonical;
        }

        private static string? FindLatestLastPt(string outputPath, string weightsName)
        {
            try
            {
                if (!Directory.Exists(outputPath))
                    return null;

                string prefix = $"train_{weightsName}";
                return Directory.GetDirectories(outputPath)
                    .Where(d =>
                    {
                        var runName = Path.GetFileName(d);
                        return runName.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                               || runName.StartsWith(prefix + "-", StringComparison.OrdinalIgnoreCase);
                    })
                    .Select(d => Path.Combine(d, "weights", "last.pt"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        public async Task<TrainingResult> Train(string datasetPath, string outputPath, TrainingOptions options)
        {
            _isTraining = true;
            _pausedByUser = false;

            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models");
                Directory.CreateDirectory(outputPath);
            }

            var result = new TrainingResult
            {
                ModelName = $"Model_{DateTime.Now:yyyyMMdd_HHmmss}",
                TrainingDate = DateTime.Now
            };

            try
            {
                lock (_metricsLock)
                    _completeMetrics = null;

                string? scriptPath = ResolveYoloTrainScriptPath();

                if (string.IsNullOrEmpty(scriptPath) || !File.Exists(scriptPath))
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = "训练脚本不存在：请将 yolo_train.py 放在程序目录或 Scripts 子目录下。",
                        Progress = 0
                    });
                    return result;
                }

                string yoloDatasetPath = await ConvertVOCToYOLO(datasetPath, outputPath, options);

                string dataYamlPath = Path.Combine(yoloDatasetPath, "data.yaml");
                if (!File.Exists(dataYamlPath))
                {
                    await CreateDataYaml(yoloDatasetPath);
                }

                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"数据集路径: {yoloDatasetPath}",
                    Progress = 0
                });

                string resumeArg = options.ResumeFromLastCheckpoint ? "1" : "0";
                if (options.ResumeFromLastCheckpoint)
                {
                    var lastHint = GetLastCheckpointPath(outputPath, options.ModelType);
                    if (!File.Exists(lastHint))
                    {
                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"警告: 未找到检查点 {lastHint}；若 Python 报错请取消「从检查点继续」并完整重训。",
                            Progress = 0
                        });
                    }
                }

                var startInfo = new ProcessStartInfo
                {
                    FileName = "python",
                    Arguments = $"\"{scriptPath}\" \"{yoloDatasetPath}\" \"{outputPath}\" {options.Epochs} {options.LearningRate} {options.BatchSize} {MapUltralyticsWeightsName(options.ModelType)} {resumeArg}",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = outputPath
                };

                _pythonProcess = new Process { StartInfo = startInfo };

                _pythonProcess.OutputDataReceived += (sender, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        ParseTrainingOutput(e.Data, options.Epochs);
                    }
                };

                _pythonProcess.ErrorDataReceived += (sender, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        var line = e.Data.Trim();
                        if (line.StartsWith("{") || Regex.IsMatch(line, @"^\s*all\s+\d+", RegexOptions.IgnoreCase) ||
                            Regex.IsMatch(line, @"^\s*\d+\s*/\s*\d+") || line.Contains("Epoch", StringComparison.OrdinalIgnoreCase))
                        {
                            ParseTrainingOutput(e.Data, options.Epochs);
                            return;
                        }

                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"日志: {e.Data}",
                            Progress = 0
                        });
                    }
                };

                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = "启动 Python 进程...",
                    Progress = 0
                });

                try
                {
                    _pythonProcess.Start();
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = "Python 进程已启动",
                        Progress = 0
                    });
                }
                catch (Exception ex)
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"启动 Python 失败: {ex.Message}",
                        Progress = 0
                    });
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = "请确保已安装 Python 并添加到 PATH",
                        Progress = 0
                    });
                    return result;
                }

                _pythonProcess.BeginOutputReadLine();
                _pythonProcess.BeginErrorReadLine();

                await _pythonProcess.WaitForExitAsync();

                if (_pausedByUser)
                {
                    _pausedByUser = false;
                    result.WasPausedByUser = true;
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = "训练已暂停。请保持输出路径与模型类型不变，勾选「从检查点继续」后再次点击「开始训练」以从 last.pt 恢复。",
                        Progress = 0
                    });
                    return result;
                }

                if (_pythonProcess.ExitCode == 0)
                {
                    ApplyCapturedMetricsToResult(result);

                    result.ModelPath = FindLatestBestPt(outputPath)
                                       ?? Path.Combine(outputPath, $"train_{MapUltralyticsWeightsName(options.ModelType)}", "weights", "best.pt");
                    if (File.Exists(result.ModelPath))
                    {
                        _modelDatabase.AddModel(
                            result.ModelName,
                            result.ModelPath,
                            options.ModelType,
                            result.Accuracy > 0 ? result.Accuracy : null);

                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"模型已保存: {result.ModelPath} | mAP50={result.Accuracy:P2} mAP50-95={result.Map50_95:P2} P={result.Precision:P2} R={result.Recall:P2}",
                            Accuracy = result.Accuracy,
                            Map50 = result.Accuracy,
                            Map50_95 = result.Map50_95,
                            Precision = result.Precision,
                            Recall = result.Recall,
                            Progress = 100
                        });
                    }
                    else
                    {
                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = "训练完成，但模型文件未找到",
                            Progress = 100
                        });
                    }
                }
                else
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"训练失败，退出码: {_pythonProcess.ExitCode}",
                        Progress = 0
                    });
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = "请检查 Python 环境和 ultralytics 是否已安装",
                        Progress = 0
                    });
                }
            }
            catch (Exception ex)
            {
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"训练错误: {ex.Message}",
                    Progress = 0
                });
            }
            finally
            {
                _isTraining = false;
                _pythonProcess?.Dispose();
            }

            return result;
        }

        private async Task<string> ConvertVOCToYOLO(string vocPath, string outputPath, TrainingOptions options)
        {
            string yoloPathEarly = Path.Combine(outputPath, "yolo_dataset");
            if (options.ResumeFromLastCheckpoint && File.Exists(Path.Combine(yoloPathEarly, "data.yaml")))
            {
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"复用现有 YOLO 数据集（跳过 VOC 转换）: {yoloPathEarly}",
                    Progress = 10
                });
                return yoloPathEarly;
            }

            vocPath = PcbVocYoloDataset.ResolveVocRoot(vocPath);

            if (!PcbVocYoloDataset.IsVocLayout(vocPath))
            {
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"找不到 VOC 目錄結構（Annotations、JPEGImages）。已嘗試解析子資料夾 VOC2007。目前路徑: {vocPath}",
                    Progress = 0
                });
            }

            string yoloPath = Path.Combine(outputPath, "yolo_dataset");

            if (Directory.Exists(yoloPath))
                Directory.Delete(yoloPath, true);

            OnTrainingProgressChanged(new TrainingProgressEventArgs
            {
                Message = "正在转换 VOC→YOLO：每张图只接受与其同名的 XML；标注内 filename 若存在须与 XML  basename 一致。可选 " + VocPairManifest.FileName + " 指定缺陷图 stem 与好图 stem 成对。",
                Progress = 0
            });

            string trainPath = Path.Combine(yoloPath, "train");
            string valPath = Path.Combine(yoloPath, "val");
            string testPath = Path.Combine(yoloPath, "test");

            Directory.CreateDirectory(trainPath);
            Directory.CreateDirectory(valPath);
            Directory.CreateDirectory(testPath);

            string annotationsDir = Path.Combine(vocPath, "Annotations");
            string imagesDir = Path.Combine(vocPath, "JPEGImages");
            string imageSetsDir = Path.Combine(vocPath, "ImageSets", "Main");

            var imageToSet = LoadImageSetMap(imageSetsDir, options);
            float trainRatio = Math.Clamp(options.TrainRatio, 0.05f, 0.95f);

            var splitNote = options.PreferTrainvalExtended && File.Exists(Path.Combine(imageSetsDir, "trainval_extended.txt"))
                ? "trainval_extended.txt（含未列入原 trainval 的样本）"
                : "trainval.txt / train.txt";
            OnTrainingProgressChanged(new TrainingProgressEventArgs
            {
                Message = $"读取划分: {splitNote} → 按「训练集比例」{trainRatio:P0} 哈希拆分 train/val；val.txt→验证集；test.txt→测试集。",
                Progress = 0
            });

            int processed = 0;

            if (VocPairManifest.TryLoad(vocPath, out var pairRows, out var manifestErr))
            {
                if (!string.IsNullOrEmpty(manifestErr))
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"{VocPairManifest.FileName}: {manifestErr}",
                        Progress = 0
                    });
                }

                int totalSteps = pairRows.Sum(r => string.IsNullOrEmpty(r.GoodStem) ? 1 : 2);
                totalSteps = Math.Max(1, totalSteps);

                foreach (var row in pairRows)
                {
                    var split = DecideTargetSplit(row.DefectStem, imageToSet, trainRatio);

                    var ok = await TryExportVocDefectByStemAsync(
                        annotationsDir, imagesDir, row.DefectStem, imageToSet,
                        trainPath, valPath, testPath, trainRatio, split);
                    if (!ok)
                    {
                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"成对清单: 缺陷样本失败 — {row.DefectStem}",
                            Progress = 0
                        });
                    }

                    processed++;
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"转换(成对): {row.DefectStem} ({processed}/{totalSteps})",
                        Progress = processed * 10.0 / totalSteps
                    });

                    if (!string.IsNullOrEmpty(row.GoodStem))
                    {
                        var okG = await TryExportGoodImageOnlyAsync(imagesDir, row.GoodStem!, trainPath, valPath, testPath, split);
                        if (!okG)
                        {
                            OnTrainingProgressChanged(new TrainingProgressEventArgs
                            {
                                Message = $"成对清单: 好图未找到 — {row.GoodStem}",
                                Progress = 0
                            });
                        }

                        processed++;
                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"转换(成对 好图): {row.GoodStem} ({processed}/{totalSteps})",
                            Progress = processed * 10.0 / totalSteps
                        });
                    }
                }
            }
            else
            {
                if (!Directory.Exists(annotationsDir))
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"Annotations 不存在: {annotationsDir}",
                        Progress = 0
                    });
                    OnTrainingProgressChanged(new TrainingProgressEventArgs { Message = "VOC 转换结束", Progress = 10 });
                    return yoloPath;
                }

                var allXmlCount = Directory.GetFiles(annotationsDir, "*.xml").Length;
                var xmlFiles = Directory.GetFiles(annotationsDir, "*.xml");
                if (options.MaxImagesForConversion > 0 && xmlFiles.Length > options.MaxImagesForConversion)
                {
                    var rnd = new Random(options.SplitRandomSeed);
                    xmlFiles = xmlFiles.OrderBy(_ => rnd.Next()).Take(options.MaxImagesForConversion).ToArray();
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"快速试训：从 {allXmlCount} 个 XML 中随机抽取 {xmlFiles.Length} 个参与转换（种子 {options.SplitRandomSeed}）。",
                        Progress = 0
                    });
                }

                int totalFiles = Math.Max(1, xmlFiles.Length);

                foreach (string xmlFile in xmlFiles)
                {
                    await TryExportSingleVocXmlAsync(xmlFile, imagesDir, imageToSet, trainPath, valPath, testPath, trainRatio, splitOverride: null);
                    processed++;
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"转换进度: {processed}/{xmlFiles.Length}",
                        Progress = processed * 10.0 / totalFiles
                    });
                }
            }

            ReportImagesWithoutMatchingAnnotations(imagesDir, annotationsDir);

            OnTrainingProgressChanged(new TrainingProgressEventArgs
            {
                Message = "VOC 格式转换完成",
                Progress = 10
            });

            return yoloPath;
        }

        private void ReportImagesWithoutMatchingAnnotations(string imagesDir, string annotationsDir)
        {
            if (!Directory.Exists(imagesDir) || !Directory.Exists(annotationsDir))
                return;

            var xmlStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(annotationsDir, "*.xml"))
                xmlStems.Add(Path.GetFileNameWithoutExtension(f));

            var missingXml = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pattern in new[] { "*.jpg", "*.jpeg", "*.png", "*.bmp" })
            {
                foreach (var f in Directory.GetFiles(imagesDir, pattern))
                {
                    var stem = Path.GetFileNameWithoutExtension(f);
                    if (!xmlStems.Contains(stem))
                        missingXml.Add(stem);
                }
            }

            if (missingXml.Count == 0)
                return;

            var sorted = missingXml.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
            var preview = string.Join(", ", sorted.Take(15));
            var suffix = sorted.Count > 15 ? $" … 共 {sorted.Count} 张" : "";
            OnTrainingProgressChanged(new TrainingProgressEventArgs
            {
                Message = $"提示: JPEGImages 中 {sorted.Count} 张在 Annotations 无同名 XML，不会参与监督训练（可作纯背景图另行拷贝）。示例: {preview}{suffix}",
                Progress = 0
            });
        }

        private sealed class CompleteTrainingMetrics
        {
            public double Map50;
            public double Map50_95;
            public double Precision;
            public double Recall;
            public double Loss;
        }

        private void ApplyCapturedMetricsToResult(TrainingResult result)
        {
            CompleteTrainingMetrics? m;
            lock (_metricsLock)
                m = _completeMetrics;

            if (m == null)
                return;

            result.Accuracy = m.Map50;
            result.Map50_95 = m.Map50_95;
            result.Precision = m.Precision;
            result.Recall = m.Recall;
            result.Loss = m.Loss;
            var p = result.Precision;
            var r = result.Recall;
            result.F1Score = p + r < 1e-9 ? 0 : 2 * p * r / (p + r);
        }

        private static string? ResolveYoloTrainScriptPath()
        {
            var asmDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location) ?? "";
            foreach (var root in new[] { AppDomain.CurrentDomain.BaseDirectory, asmDir })
            {
                if (string.IsNullOrEmpty(root))
                    continue;
                foreach (var rel in new[] { "yolo_train.py", Path.Combine("Scripts", "yolo_train.py") })
                {
                    var p = Path.Combine(root, rel);
                    if (File.Exists(p))
                        return p;
                }
            }

            return null;
        }

        private static string? FindLatestBestPt(string outputPath)
        {
            try
            {
                if (!Directory.Exists(outputPath))
                    return null;
                return Directory.GetDirectories(outputPath, "train_*")
                    .Select(d => Path.Combine(d, "weights", "best.pt"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static Dictionary<string, string> LoadImageSetMap(string imageSetsDir, TrainingOptions options)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void Ingest(string fileName, string label)
            {
                var p = Path.Combine(imageSetsDir, fileName);
                if (!File.Exists(p))
                    return;
                foreach (var line in File.ReadAllLines(p))
                {
                    var t = line.Trim();
                    if (!string.IsNullOrEmpty(t))
                        map[t] = label;
                }
            }

            var extended = Path.Combine(imageSetsDir, "trainval_extended.txt");
            if (options.PreferTrainvalExtended && File.Exists(extended))
                Ingest("trainval_extended.txt", "trainval");
            else
            {
                Ingest("trainval.txt", "trainval");
                Ingest("train.txt", "trainval");
            }

            Ingest("val.txt", "valonly");
            Ingest("test.txt", "test");
            return map;
        }

        private static string DecideTargetSplit(string imageBaseName, Dictionary<string, string> imageToSet, float trainRatio)
        {
            if (imageToSet.TryGetValue(imageBaseName, out var set))
            {
                if (set == "test")
                    return "test";
                if (set == "valonly")
                    return "val";
            }

            uint bucket = (uint)Math.Abs(string.GetHashCode(imageBaseName, StringComparison.Ordinal));
            return (bucket % 100) < (uint)(trainRatio * 100f) ? "train" : "val";
        }

        private static bool TryResolveJpegPath(string imagesDir, string stem, out string path)
        {
            foreach (var ext in new[] { ".jpg", ".jpeg", ".png", ".bmp" })
            {
                var p = Path.Combine(imagesDir, stem + ext);
                if (File.Exists(p))
                {
                    path = p;
                    return true;
                }
            }

            path = "";
            return false;
        }

        private async Task<bool> TryExportVocDefectByStemAsync(
            string annotationsDir,
            string imagesDir,
            string stem,
            Dictionary<string, string> imageToSet,
            string trainPath,
            string valPath,
            string testPath,
            float trainRatio,
            string splitHint)
        {
            var xmlPath = Path.Combine(annotationsDir, stem + ".xml");
            if (!File.Exists(xmlPath))
                return false;
            return await TryExportSingleVocXmlAsync(xmlPath, imagesDir, imageToSet, trainPath, valPath, testPath, trainRatio, splitHint);
        }

        private async Task<bool> TryExportGoodImageOnlyAsync(
            string imagesDir,
            string stem,
            string trainPath,
            string valPath,
            string testPath,
            string splitHint)
        {
            if (!TryResolveJpegPath(imagesDir, stem, out var imagePath))
                return false;

            string targetDir = splitHint switch
            {
                "test" => testPath,
                "val" => valPath,
                _ => trainPath
            };

            var txtPath = Path.Combine(targetDir, stem + ".txt");
            await File.WriteAllTextAsync(txtPath, "");

            var destImagePath = Path.Combine(targetDir, Path.GetFileName(imagePath));
            if (!File.Exists(destImagePath))
                File.Copy(imagePath, destImagePath);

            return true;
        }

        private async Task<bool> TryExportSingleVocXmlAsync(
            string xmlFile,
            string imagesDir,
            Dictionary<string, string> imageToSet,
            string trainPath,
            string valPath,
            string testPath,
            float trainRatio,
            string? splitOverride)
        {
            try
            {
                string imageBaseName = Path.GetFileNameWithoutExtension(xmlFile);

                if (!TryResolveJpegPath(imagesDir, imageBaseName, out var imagePath))
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"跳过（存在 XML 但 JPEGImages 无同名图像）: {imageBaseName}",
                        Progress = 0
                    });
                    return false;
                }

                var doc = XDocument.Load(xmlFile);
                var fnodes = doc.Descendants("filename").Select(e => e.Value.Trim()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
                if (fnodes.Count > 1)
                {
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"跳过（单个 XML 多个 filename）: {imageBaseName}",
                        Progress = 0
                    });
                    return false;
                }

                if (fnodes.Count == 1)
                {
                    var stem = Path.GetFileNameWithoutExtension(fnodes[0]);
                    if (!stem.Equals(imageBaseName, StringComparison.OrdinalIgnoreCase))
                    {
                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = $"跳过（XML 名与标注 filename 不一致）: xml={imageBaseName}, file={fnodes[0]}",
                            Progress = 0
                        });
                        return false;
                    }
                }

                int width;
                int height;
                var sizeEl = doc.Descendants("size").FirstOrDefault();
                if (sizeEl != null)
                {
                    width = int.Parse(sizeEl.Element("width")?.Value ?? "0");
                    height = int.Parse(sizeEl.Element("height")?.Value ?? "0");
                }
                else
                {
                    var wEl = doc.Descendants("width").FirstOrDefault();
                    var hEl = doc.Descendants("height").FirstOrDefault();
                    if (wEl == null || hEl == null)
                        return false;
                    width = int.Parse(wEl.Value);
                    height = int.Parse(hEl.Value);
                }

                if (width <= 0 || height <= 0)
                    return false;

                var yoloLines = new List<string>();
                foreach (var obj in doc.Descendants("object"))
                {
                    string className = obj.Element("name")?.Value ?? "Unknown";
                    int classId = GetClassId(className);

                    if (classId < 0)
                        continue;

                    var bndbox = obj.Element("bndbox");
                    if (bndbox == null)
                        continue;

                    float xmin = float.Parse(bndbox.Element("xmin")?.Value ?? "0");
                    float ymin = float.Parse(bndbox.Element("ymin")?.Value ?? "0");
                    float xmax = float.Parse(bndbox.Element("xmax")?.Value ?? "0");
                    float ymax = float.Parse(bndbox.Element("ymax")?.Value ?? "0");

                    float x = (xmin + xmax) / 2 / width;
                    float y = (ymin + ymax) / 2 / height;
                    float w = (xmax - xmin) / width;
                    float h = (ymax - ymin) / height;

                    yoloLines.Add($"{classId} {x:F6} {y:F6} {w:F6} {h:F6}");
                }

                string targetDir;
                if (splitOverride != null)
                {
                    targetDir = splitOverride switch
                    {
                        "test" => testPath,
                        "val" => valPath,
                        _ => trainPath
                    };
                }
                else
                {
                    var split = DecideTargetSplit(imageBaseName, imageToSet, trainRatio);
                    targetDir = split switch
                    {
                        "test" => testPath,
                        "val" => valPath,
                        _ => trainPath
                    };
                }

                string txtPath = Path.Combine(targetDir, imageBaseName + ".txt");
                if (yoloLines.Count > 0)
                    await File.WriteAllLinesAsync(txtPath, yoloLines);
                else
                    await File.WriteAllTextAsync(txtPath, "");

                string destImagePath = Path.Combine(targetDir, Path.GetFileName(imagePath));
                if (!File.Exists(destImagePath))
                    File.Copy(imagePath, destImagePath);

                return true;
            }
            catch (Exception ex)
            {
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"处理文件失败: {Path.GetFileName(xmlFile)} - {ex.Message}",
                    Progress = 0
                });
                return false;
            }
        }

        private int GetClassId(string className) => PcbVocYoloDataset.GetYoloClassId(className);

        /// <summary>將 UI 選項對應到 ultralytics 預設權重檔名（如 yolov8n.pt）及 train_ 目录名。</summary>
        public static string MapUltralyticsWeightsName(string? uiModelType)
        {
            if (string.IsNullOrWhiteSpace(uiModelType))
                return "yolov8n";

            var key = uiModelType.Trim();
            return key.ToLowerInvariant() switch
            {
                "yolov8" or "yolov8n" => "yolov8n",
                "yolov8s" => "yolov8s",
                "yolov8m" => "yolov8m",
                "yolov11" or "yolo11" or "yolov11n" or "yolo11n" => "yolo11n",
                "yolo11s" or "yolov11s" => "yolo11s",
                "faster r-cnn" or "ssd" => "yolov8n",
                _ => key.EndsWith(".pt", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(key)
                    : (key.StartsWith("yolo", StringComparison.OrdinalIgnoreCase) ? key : "yolov8n")
            };
        }

        private void ParseTrainingOutput(string output, int totalEpochs)
        {
            try
            {
                var line = output.TrimEnd();
                if (string.IsNullOrWhiteSpace(line))
                    return;

                if (line.StartsWith("{"))
                {
                    ParseTrainingJsonLine(line, totalEpochs);
                    return;
                }

                var allMatch = Regex.Match(line,
                    @"^\s*all\s+\d+\s+\d+\s+(?<p>[\d.]+)\s+(?<r>[\d.]+)\s+(?<m50>[\d.]+)\s+(?<m95>[\d.]+)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (allMatch.Success)
                {
                    var P = double.Parse(allMatch.Groups["p"].Value, CultureInfo.InvariantCulture);
                    var R = double.Parse(allMatch.Groups["r"].Value, CultureInfo.InvariantCulture);
                    var map50 = double.Parse(allMatch.Groups["m50"].Value, CultureInfo.InvariantCulture);
                    var map5095 = double.Parse(allMatch.Groups["m95"].Value, CultureInfo.InvariantCulture);

                    var epochProg = totalEpochs > 0 ? Math.Clamp(10 + 85.0 * TryParseLeadingEpoch(line) / totalEpochs, 10, 95) : 50.0;
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        Message = $"验证: P={P:F3} R={R:F3} mAP50={map50:F3} mAP50-95={map5095:F3}",
                        Precision = P,
                        Recall = R,
                        Accuracy = map50,
                        Map50 = map50,
                        Map50_95 = map5095,
                        Progress = epochProg
                    });
                    return;
                }

                var epochMatch = Regex.Match(line, @"^\s*(\d+)\s*/\s*(\d+)");
                if (epochMatch.Success &&
                    int.TryParse(epochMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var curEp) &&
                    int.TryParse(epochMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var totEp) &&
                    totEp > 0)
                {
                    var te = totalEpochs > 0 ? totalEpochs : totEp;
                    OnTrainingProgressChanged(new TrainingProgressEventArgs
                    {
                        CurrentEpoch = curEp,
                        TotalEpochs = te,
                        Progress = 10 + curEp * 85.0 / te,
                        Message = line
                    });
                    return;
                }

                OnTrainingProgressChanged(new TrainingProgressEventArgs { Message = line, Progress = 0 });
            }
            catch
            {
                // 单行解析失败时忽略，避免打断训练
            }
        }

        private static int TryParseLeadingEpoch(string line)
        {
            var m = Regex.Match(line, @"^\s*(\d+)\s*/\s*(\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var e)
                ? e
                : 0;
        }

        private void ParseTrainingJsonLine(string line, int totalEpochs)
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "" : "";
            var message = root.TryGetProperty("message", out var mEl) ? mEl.GetString() ?? "" : "";

            switch (type)
            {
                case "error":
                    OnTrainingProgressChanged(new TrainingProgressEventArgs { Message = message, Progress = 0 });
                    return;
                case "warning":
                case "info":
                    if (!string.IsNullOrEmpty(message))
                        OnTrainingProgressChanged(new TrainingProgressEventArgs { Message = message, Progress = 0 });
                    return;
                case "complete":
                    {
                        double map50 = 0, map5095 = 0, prec = 0, rec = 0, loss = 0;
                        if (root.TryGetProperty("metrics", out var metrics))
                        {
                            map50 = ReadMetric(metrics, "mAP50", "map50");
                            map5095 = ReadMetric(metrics, "mAP50_95", "mAP50-95", "map5095");
                            prec = ReadMetric(metrics, "precision");
                            rec = ReadMetric(metrics, "recall");
                            loss = ReadMetric(metrics, "loss");
                        }

                        lock (_metricsLock)
                        {
                            _completeMetrics = new CompleteTrainingMetrics
                            {
                                Map50 = map50,
                                Map50_95 = map5095,
                                Precision = prec,
                                Recall = rec,
                                Loss = loss
                            };
                        }

                        var summary =
                            $"训练结束 JSON 指标 mAP50={map50:F4} mAP50-95={map5095:F4} P={prec:F4} R={rec:F4}" +
                            (string.IsNullOrEmpty(message) ? "" : $" | {message}");

                        OnTrainingProgressChanged(new TrainingProgressEventArgs
                        {
                            Message = summary,
                            Accuracy = map50,
                            Map50 = map50,
                            Map50_95 = map5095,
                            Precision = prec,
                            Recall = rec,
                            Loss = loss,
                            Progress = totalEpochs > 0 ? 95 : 100
                        });
                        return;
                    }
                default:
                    if (!string.IsNullOrEmpty(message))
                        OnTrainingProgressChanged(new TrainingProgressEventArgs { Message = message, Progress = 0 });
                    break;
            }
        }

        private static double ReadMetric(JsonElement obj, params string[] names)
        {
            foreach (var name in names)
            {
                if (!obj.TryGetProperty(name, out var el))
                    continue;
                return el.ValueKind switch
                {
                    JsonValueKind.Number => el.TryGetDouble(out var d) ? d : 0,
                    JsonValueKind.String => double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ds)
                        ? ds
                        : 0,
                    _ => 0
                };
            }

            return 0;
        }

        private async Task CreateDataYaml(string datasetPath)
        {
            string yamlContent = $@"train: {Path.Combine(datasetPath, "train").Replace("\\", "/")}
val: {Path.Combine(datasetPath, "val").Replace("\\", "/")}
test: {Path.Combine(datasetPath, "test").Replace("\\", "/")}

nc: 18
names:
  0: MissingHole
  1: MouseBite
  2: OpenCircuit
  3: Short
  4: Spur
  5: CopperExposure
  6: SolderBall
  7: MissingComponent
  8: Misalignment
  9: Tombstone
  10: Bridging
  11: PinHole
  12: Cracks
  13: Delamination
  14: Warping
  15: Oxidation
  16: Scratches
  17: Contamination
";
            await File.WriteAllTextAsync(Path.Combine(datasetPath, "data.yaml"), yamlContent);
        }

        public Task CancelTraining()
        {
            _pausedByUser = false;
            try
            {
                _pythonProcess?.Kill();
            }
            catch
            {
                // ignore
            }

            return Task.CompletedTask;
        }

        public void PauseTraining()
        {
            if (_pythonProcess == null || _pythonProcess.HasExited)
            {
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = "无法暂停：当前没有正在运行的 Python 训练（可能仍在 VOC→YOLO 转换，请稍候）。",
                    Progress = 0
                });
                return;
            }

            _pausedByUser = true;
            try
            {
                _pythonProcess.Kill();
            }
            catch (Exception ex)
            {
                _pausedByUser = false;
                OnTrainingProgressChanged(new TrainingProgressEventArgs
                {
                    Message = $"暂停失败: {ex.Message}",
                    Progress = 0
                });
            }
        }

        public bool IsTraining()
        {
            return _isTraining;
        }

        protected virtual void OnTrainingProgressChanged(TrainingProgressEventArgs e)
        {
            TrainingProgressChanged?.Invoke(this, e);
        }
    }
}