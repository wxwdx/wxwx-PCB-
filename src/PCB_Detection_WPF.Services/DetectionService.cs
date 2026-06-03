
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Models;
using Point = PCB_Detection_WPF.Core.Models.Point;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using HalconDotNet;

namespace PCB_Detection_WPF.Services
{
    public class DetectionService : IDetectionService
    {
        private bool _opencvModelLoaded = false;
        private bool _halconModelLoaded = false;
        private bool _yoloModelLoaded = false;
        
        private InferenceSession? _onnxSession;
        private string[]? _classNames;
        private int _inputWidth = 640;
        private int _inputHeight = 640;
        private float _confidenceThreshold = 0.55f;
        private float _nmsThreshold = 0.45f;
        private bool _halconReferenceTranslationAlign = true;
        private readonly ModelDatabaseService _modelDatabase;
        private string _currentModelName = "未加载模型";
        private string _currentModelPath = string.Empty;

        public DetectionService()
        {
            _modelDatabase = new ModelDatabaseService();
            LoadLatestModelFromDatabase();
        }

        public string CurrentModelName => _currentModelName;
        public string CurrentModelPath => _currentModelPath;

        private void LoadLatestModelFromDatabase()
        {
            var activeModel = _modelDatabase.GetActiveModel();
            if (activeModel != null && File.Exists(activeModel.Path))
            {
                string onnxPath = Path.ChangeExtension(activeModel.Path, ".onnx");
                if (File.Exists(onnxPath))
                {
                    LoadYOLOModel(onnxPath);
                    _currentModelName = activeModel.Name;
                    _currentModelPath = onnxPath;
                }
                else
                {
                    ConvertPTToONNX(activeModel.Path);
                    if (File.Exists(onnxPath))
                    {
                        LoadYOLOModel(onnxPath);
                        _currentModelName = activeModel.Name;
                        _currentModelPath = onnxPath;
                    }
                }
            }
        }

        private void ConvertPTToONNX(string ptPath)
        {
            try
            {
                string scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "convert_to_onnx.py");
                if (!File.Exists(scriptPath))
                {
                    string pythonCode = @"
import sys
from ultralytics import YOLO

model = YOLO(sys.argv[1])
model.export(format='onnx', opset=12)
";
                    File.WriteAllText(scriptPath, pythonCode);
                }

                var process = new System.Diagnostics.Process
                {
                    StartInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "python",
                        Arguments = $"\"{scriptPath}\" \"{ptPath}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        WorkingDirectory = Path.GetDirectoryName(ptPath)
                    }
                };
                process.Start();
                process.WaitForExit();
            }
            catch { }
        }

        public async Task<DetectionResult> Detect(string imagePath, DetectionMethod method)
        {
            var startTime = DateTime.Now;
            
            var result = new DetectionResult
            {
                ImagePath = imagePath,
                Method = method,
                Timestamp = DateTime.Now
            };

            switch (method)
            {
                case DetectionMethod.OpenCV:
                    result.Defects = await DetectWithOpenCV(imagePath);
                    break;
                case DetectionMethod.Halcon:
                    result.Defects = await DetectWithHalcon(imagePath);
                    break;
                case DetectionMethod.YOLO:
                    result.Defects = await DetectWithYOLO(imagePath);
                    break;
            }

            result.ProcessingTime = DateTime.Now - startTime;
            result.Confidence = result.Defects.Any() ? result.Defects.Average(d => d.Confidence) : 0;

            return result;
        }

        public async Task<List<DetectionResult>> BatchDetect(List<string> imagePaths, DetectionMethod method)
        {
            var results = new List<DetectionResult>();
            foreach (var path in imagePaths)
            {
                results.Add(await Detect(path, method));
            }
            return results;
        }

        public void LoadModel(string modelPath, DetectionMethod method)
        {
            switch (method)
            {
                case DetectionMethod.OpenCV:
                    _opencvModelLoaded = true;
                    break;
                case DetectionMethod.Halcon:
                    _halconModelLoaded = true;
                    break;
                case DetectionMethod.YOLO:
                    LoadYOLOModel(modelPath);
                    _currentModelName = Path.GetFileNameWithoutExtension(modelPath);
                    _currentModelPath = modelPath;
                    
                    _modelDatabase.AddModel(
                        _currentModelName,
                        modelPath,
                        "YOLO",
                        0);
                    break;
            }
        }

        public bool IsModelLoaded(DetectionMethod method)
        {
            switch (method)
            {
                case DetectionMethod.OpenCV:
                    return _opencvModelLoaded;
                case DetectionMethod.Halcon:
                    return _halconModelLoaded;
                case DetectionMethod.YOLO:
                    return _yoloModelLoaded;
                default:
                    return false;
            }
        }

        public List<DefectType> GetSupportedDefectTypes(DetectionMethod method)
        {
            return Enum.GetValues(typeof(DefectType)).Cast<DefectType>().ToList();
        }

        public void SetYoloInferenceThresholds(float confidence, float nms)
        {
            _confidenceThreshold = Math.Clamp(confidence, 0.01f, 0.999f);
            _nmsThreshold = Math.Clamp(nms, 0.01f, 0.999f);
        }

        public void SetHalconReferenceTranslationAlign(bool enabled) =>
            _halconReferenceTranslationAlign = enabled;

        public async Task<VocDetectionEvalSummary> EvaluateAgainstVocGroundTruthAsync(
            IReadOnlyList<string> imagePaths,
            DetectionMethod method,
            float iouThreshold,
            float minPredictionConfidence,
            CancellationToken cancellationToken = default)
        {
            var rows = new List<(string Path, IReadOnlyList<DetectedDefect> Predictions, IReadOnlyList<DetectedDefect> GroundTruth)>();
            int skipped = 0;

            foreach (var path in imagePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var xml = VocAnnotationIo.FindGroundTruthXml(path);
                if (string.IsNullOrEmpty(xml) || !File.Exists(xml))
                {
                    skipped++;
                    continue;
                }

                var gt = VocAnnotationIo.ReadGroundTruthDetections(xml);
                if (gt.Count == 0)
                {
                    skipped++;
                    continue;
                }

                var det = await Detect(path, method).ConfigureAwait(false);
                rows.Add((path, det.Defects, gt));
            }

            var summary = VocDetectionEvaluator.Aggregate(rows, iouThreshold, minPredictionConfidence);
            summary.ImagesSkippedNoGroundTruth = skipped;
            return summary;
        }

        public VocDetectionEvalSummary EvaluateCachedAgainstVocGroundTruth(
            IReadOnlyList<(string ImagePath, IReadOnlyList<DetectedDefect>? Predictions)> items,
            float iouThreshold,
            float minPredictionConfidence)
        {
            var rows = new List<(string Path, IReadOnlyList<DetectedDefect> Predictions, IReadOnlyList<DetectedDefect> GroundTruth)>();
            var skipped = 0;

            foreach (var (path, predictions) in items)
            {
                var xml = VocAnnotationIo.FindGroundTruthXml(path);
                if (string.IsNullOrEmpty(xml) || !File.Exists(xml))
                {
                    skipped++;
                    continue;
                }

                var gt = VocAnnotationIo.ReadGroundTruthDetections(xml);
                if (gt.Count == 0)
                {
                    skipped++;
                    continue;
                }

                var preds = (IReadOnlyList<DetectedDefect>)(predictions ?? Array.Empty<DetectedDefect>());
                rows.Add((path, preds, gt));
            }

            var summary = VocDetectionEvaluator.Aggregate(rows, iouThreshold, minPredictionConfidence);
            summary.ImagesSkippedNoGroundTruth = skipped;
            return summary;
        }

        public Task SaveDetectionVocXmlAsync(string imagePath, IReadOnlyList<DetectedDefect> defects, string outputXmlPath, CancellationToken cancellationToken = default)
        {
            return Task.Run(
                () =>
                {
                    using var mat = Cv2.ImRead(imagePath, ImreadModes.Color);
                    if (mat.Empty())
                        return;
                    VocAnnotationIo.SavePredictionVocXml(
                        imagePath,
                        defects,
                        outputXmlPath,
                        mat.Width,
                        mat.Height);
                },
                cancellationToken);
        }

        public Task SaveDetectionVisualizationAsync(string imagePath, IReadOnlyList<DetectedDefect> defects, string outputImagePath)
        {
            return Task.Run(() =>
            {
                using var mat = Cv2.ImRead(imagePath, ImreadModes.Color);
                if (mat.Empty())
                    return;

                foreach (var d in defects)
                {
                    if (d.BoundingBox == null || d.BoundingBox.Count < 2)
                        continue;
                    int x1 = (int)Math.Round(d.BoundingBox[0].X);
                    int y1 = (int)Math.Round(d.BoundingBox[0].Y);
                    int x2 = (int)Math.Round(d.BoundingBox[1].X);
                    int y2 = (int)Math.Round(d.BoundingBox[1].Y);
                    var color = new Scalar(0, 0, 255);
                    try
                    {
                        var c = (Color)new ColorConverter().ConvertFromString(d.Color ?? "#FF0000")!;
                        color = new Scalar(c.B, c.G, c.R);
                    }
                    catch
                    {
                        // 使用預設紅色
                    }

                    Cv2.Rectangle(mat, new OpenCvSharp.Point(x1, y1), new OpenCvSharp.Point(x2, y2), color, 2);
                    var label = $"{d.DefectTypeName} {d.Confidence:P0}";
                    Cv2.PutText(mat, label, new OpenCvSharp.Point(x1, Math.Max(15, y1 - 4)),
                        HersheyFonts.HersheySimplex, 0.45, color, 1);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(outputImagePath) ?? ".");
                Cv2.ImWrite(outputImagePath, mat);
            });
        }

        private async Task<List<DetectedDefect>> DetectWithOpenCV(string imagePath)
        {
            var defects = new List<DetectedDefect>();

            try
            {
                using var mat = Cv2.ImRead(imagePath, ImreadModes.Color);
                if (mat.Empty())
                {
                    return await Task.FromResult(defects);
                }

                int width = mat.Width;
                int height = mat.Height;

                using var gray = new Mat();
                Cv2.CvtColor(mat, gray, ColorConversionCodes.BGR2GRAY);

                using var blurred = new Mat();
                Cv2.GaussianBlur(gray, blurred, new OpenCvSharp.Size(5, 5), 0);

                using var edges = new Mat();
                Cv2.Canny(blurred, edges, 30, 100);

                using var dilated = new Mat();
                var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(3, 3));
                Cv2.Dilate(edges, dilated, kernel, iterations: 2);

                OpenCvSharp.Point[][] contours;
                HierarchyIndex[] hierarchy;
                Cv2.FindContours(dilated, out contours, out hierarchy, RetrievalModes.External, ContourApproximationModes.ApproxSimple);

                foreach (var contour in contours)
                {
                    var rect = Cv2.BoundingRect(contour);
                    double area = Cv2.ContourArea(contour);

                    if (area < 20 || area > 10000)
                        continue;

                    System.Diagnostics.Debug.WriteLine($"[OpenCV] contour area={area:F2}, rect={rect.X},{rect.Y},{rect.Width},{rect.Height}");

                    int x1 = Math.Max(0, rect.X);
                    int y1 = Math.Max(0, rect.Y);
                    int x2 = Math.Min(width, rect.X + rect.Width);
                    int y2 = Math.Min(height, rect.Y + rect.Height);

                    DefectType defectType = ClassifyDefectByArea(area, rect.Width, rect.Height);
                    string defectTypeName = defectType.ToString();

                    defects.Add(new DetectedDefect
                    {
                        DefectType = defectType,
                        DefectTypeName = defectTypeName,
                        BoundingBox = new List<Core.Models.Point>
                        {
                            new Core.Models.Point(x1, y1),
                            new Core.Models.Point(x2, y2)
                        },
                        Confidence = CalculateConfidence(area, width * height),
                        Color = GetDefectColor(defectType)
                    });
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"OpenCV检测错误: {ex.Message}");
            }

            System.Diagnostics.Debug.WriteLine($"[OpenCV] 检测结果数量={defects.Count}");
            return await Task.FromResult(defects);
        }

        private async Task<List<DetectedDefect>> DetectWithHalcon(string imagePath)
        {
            var defects = new List<DetectedDefect>();

            try
            {
                System.Diagnostics.Debug.WriteLine($"[HALCON] 开始检测: {imagePath}");

                // 差分應為「待測壞板 − 好板」：若使用者打開的是 *_normal，自動改用同組 *_defect 作待測圖
                string testImagePath = ResolveHalconTestImageForDifference(imagePath);
                string referenceImagePath = FindReferenceImage(testImagePath);

                System.Diagnostics.Debug.WriteLine($"[HALCON] 待测图: {testImagePath}");
                System.Diagnostics.Debug.WriteLine($"[HALCON] 参考图: {(string.IsNullOrEmpty(referenceImagePath) ? "<未找到>" : referenceImagePath)}");

                if (string.IsNullOrEmpty(referenceImagePath))
                {
                    System.Diagnostics.Debug.WriteLine("[HALCON] 未找到参考图，降级到单图差分流程。");
                    return await DetectWithHalconSimple(imagePath);
                }

                HObject ho_Image = null;
                HObject ho_ReferenceImage = null;
                HObject ho_ImageGray = null;
                HObject ho_ReferenceGray = null;
                HObject ho_RefMatched = null;
                HObject ho_AbsDiff = null;
                HObject ho_GaussDiff = null;
                HObject ho_InnerRoi = null;
                HObject ho_DiffReduced = null;

                try
                {
                    HOperatorSet.GenEmptyObj(out ho_Image);
                    HOperatorSet.GenEmptyObj(out ho_ReferenceImage);
                    HOperatorSet.GenEmptyObj(out ho_ImageGray);
                    HOperatorSet.GenEmptyObj(out ho_ReferenceGray);

                    HOperatorSet.ReadImage(out ho_Image, testImagePath);
                    HOperatorSet.ReadImage(out ho_ReferenceImage, referenceImagePath);

                    HTuple hv_Width, hv_Height;
                    HOperatorSet.GetImageSize(ho_Image, out hv_Width, out hv_Height);
                    int width = hv_Width.I;
                    int height = hv_Height.I;

                    System.Diagnostics.Debug.WriteLine($"[HALCON] 图像尺寸: {width}x{height}");

                    HTuple hv_RefW, hv_RefH;
                    HOperatorSet.GetImageSize(ho_ReferenceImage, out hv_RefW, out hv_RefH);
                    if (hv_RefW.I != width || hv_RefH.I != height)
                    {
                        HObject ho_RefScaled = null;
                        HOperatorSet.GenEmptyObj(out ho_RefScaled);
                        HOperatorSet.ZoomImageSize(ho_ReferenceImage, out ho_RefScaled, hv_Width, hv_Height, "constant");
                        ho_ReferenceImage.Dispose();
                        ho_ReferenceImage = ho_RefScaled;
                    }

                    HOperatorSet.Rgb1ToGray(ho_Image, out ho_ImageGray);
                    HOperatorSet.Rgb1ToGray(ho_ReferenceImage, out ho_ReferenceGray);

                    System.Diagnostics.Debug.WriteLine("[HALCON] 已转换灰度图。");

                    if (_halconReferenceTranslationAlign &&
                        TryEstimateTranslationPhaseCorrelate(referenceImagePath, testImagePath, width, height, out var shiftCol, out var shiftRow))
                    {
                        System.Diagnostics.Debug.WriteLine($"[HALCON] 平移对齐成功: col={shiftCol:F2}, row={shiftRow:F2}");
                        HOperatorSet.HomMat2dIdentity(out HTuple homId);
                        HOperatorSet.HomMat2dTranslate(homId, shiftCol, shiftRow, out HTuple homT);
                        HObject ho_AlignedRef = null;
                        HOperatorSet.GenEmptyObj(out ho_AlignedRef);
                        HOperatorSet.AffineTransImageSize(
                            ho_ReferenceGray,
                            out ho_AlignedRef,
                            homT,
                            "bilinear",
                            hv_Width,
                            hv_Height);
                        ho_ReferenceGray.Dispose();
                        ho_ReferenceGray = ho_AlignedRef;
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("[HALCON] 未启用或未成功平移对齐。");
                    }

                    // 參考圖灰度對齊到待測圖（均值+對比度），減輕整體明暗差
                    ho_RefMatched = HalconMatchReferenceGrayscale(ho_ImageGray, ho_ReferenceGray, width, height);
                    System.Diagnostics.Debug.WriteLine("[HALCON] 已完成灰度匹配。");

                    // 絕對差分：亮暗變化均視為異常，比單向 SubImage 更穩
                    HOperatorSet.AbsDiffImage(ho_ImageGray, ho_RefMatched, out ho_AbsDiff, 1);
                    System.Diagnostics.Debug.WriteLine("[HALCON] 已生成绝对差分图。");

                    // 輕微平滑（掩膜尺寸須為合法奇數）；過強會抹掉小缺陷
                    HOperatorSet.GaussImage(ho_AbsDiff, out ho_GaussDiff, 3);

                    // 內縮 ROI，減少板邊、夾具造成的假差分
                    int edgeMargin = Math.Max(4, (int)Math.Round(Math.Min(width, height) * 0.02));
                    System.Diagnostics.Debug.WriteLine($"[HALCON] ROI 边距: {edgeMargin}");
                    HOperatorSet.GenRectangle1(out ho_InnerRoi, edgeMargin, edgeMargin, height - 1 - edgeMargin, width - 1 - edgeMargin);
                    HOperatorSet.ReduceDomain(ho_GaussDiff, ho_InnerRoi, out ho_DiffReduced);

                    defects = HalconSegmentDifferenceRegionsMultiPass(ho_DiffReduced, width, height);
                    System.Diagnostics.Debug.WriteLine($"[HALCON] 第一轮分割结果: {defects.Count}");

                    // 仍為 0：跳過強度對齊（僅幾何對齊後的參考），避免 ScaleImage 把小差異抹平
                    if (defects.Count == 0)
                    {
                        HObject ho_AbsPlain = null;
                        HObject ho_GaussPlain = null;
                        HObject ho_PlainReduced = null;
                        try
                        {
                            HOperatorSet.AbsDiffImage(ho_ImageGray, ho_ReferenceGray, out ho_AbsPlain, 1);
                            HOperatorSet.GaussImage(ho_AbsPlain, out ho_GaussPlain, 3);
                            HOperatorSet.ReduceDomain(ho_GaussPlain, ho_InnerRoi, out ho_PlainReduced);
                            defects = HalconSegmentDifferenceRegionsMultiPass(ho_PlainReduced, width, height);
                            System.Diagnostics.Debug.WriteLine($"[HALCON] 第二轮分割结果: {defects.Count}");
                        }
                        finally
                        {
                            ho_AbsPlain?.Dispose();
                            ho_GaussPlain?.Dispose();
                            ho_PlainReduced?.Dispose();
                        }
                    }

                    // 仍為 0：對未平滑的絕對差分再分割（保留細小差異）
                    if (defects.Count == 0)
                    {
                        HObject ho_RawReduced = null;
                        try
                        {
                            HOperatorSet.ReduceDomain(ho_AbsDiff, ho_InnerRoi, out ho_RawReduced);
                            defects = HalconSegmentDifferenceRegionsMultiPass(ho_RawReduced, width, height);
                            System.Diagnostics.Debug.WriteLine($"[HALCON] 第三轮分割结果: {defects.Count}");
                        }
                        finally
                        {
                            ho_RawReduced?.Dispose();
                        }
                    }

                    defects = MergeOverlappingHalconDefects(defects, iouThreshold: 0.45);
                    System.Diagnostics.Debug.WriteLine($"[HALCON] 合并后结果: {defects.Count}");

                    if (defects.Count == 0)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"Halcon 参考差分未检出区域。待测={testImagePath} 参考={referenceImagePath}。" +
                            " 若图为强二值化且好坏板几乎一致，差分可能接近全零。");
                    }
                }
                finally
                {
                    ho_Image?.Dispose();
                    ho_ReferenceImage?.Dispose();
                    ho_ImageGray?.Dispose();
                    ho_ReferenceGray?.Dispose();
                    ho_RefMatched?.Dispose();
                    ho_AbsDiff?.Dispose();
                    ho_GaussDiff?.Dispose();
                    ho_InnerRoi?.Dispose();
                    ho_DiffReduced?.Dispose();
                }
            }
            catch (HalconException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Halcon检测错误: {ex.Message}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Halcon检测异常: {ex.Message}");
            }

            return await Task.FromResult(defects);
        }

        /// <summary>
        /// 待測圖應為壞板與好板做差分。若當前路徑是 *_normal（好板），自動改用同前綴 *_defect（若存在）。
        /// </summary>
        private static string ResolveHalconTestImageForDifference(string imagePath)
        {
            string? dir = Path.GetDirectoryName(imagePath);
            string stem = Path.GetFileNameWithoutExtension(imagePath);
            string ext = Path.GetExtension(imagePath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem))
                return imagePath;

            // 數據集常見：00041_00041000.jpg 與 00041_00041000_defect.jpg / _normal.jpg 並存；差分待測必須是壞板
            bool stemHasPairSuffix =
                stem.EndsWith("_defect", StringComparison.OrdinalIgnoreCase) ||
                stem.EndsWith("_bad", StringComparison.OrdinalIgnoreCase) ||
                stem.EndsWith("_normal", StringComparison.OrdinalIgnoreCase) ||
                stem.EndsWith("_good", StringComparison.OrdinalIgnoreCase) ||
                stem.EndsWith("_ok", StringComparison.OrdinalIgnoreCase);
            if (!stemHasPairSuffix)
            {
                foreach (var tryExt in string.IsNullOrEmpty(ext)
                             ? new[] { ".jpg", ".jpeg", ".png", ".bmp" }
                             : new[] { ext })
                {
                    string defectSibling = Path.Combine(dir, stem + "_defect" + tryExt);
                    if (File.Exists(defectSibling))
                        return defectSibling;
                }
            }

            foreach (var goodSuffix in new[] { "_normal", "_good", "_ok" })
            {
                if (!stem.EndsWith(goodSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string prefix = stem[..^goodSuffix.Length];
                foreach (var badSuffix in new[] { "_defect", "_bad" })
                {
                    foreach (var tryExt in string.IsNullOrEmpty(ext)
                                 ? new[] { ".jpg", ".jpeg", ".png", ".bmp" }
                                 : new[] { ext })
                    {
                        string candidate = Path.Combine(dir, prefix + badSuffix + tryExt);
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }
            }

            return imagePath;
        }

        /// <summary>對同一差分圖依次嘗試多種閾值/形態學，直到得到區域。</summary>
        private List<DetectedDefect> HalconSegmentDifferenceRegionsMultiPass(HObject ho_DiffReduced, int width, int height)
        {
            for (int mode = 0; mode <= 6; mode++)
            {
                var found = HalconSegmentDifferenceRegions(ho_DiffReduced, width, height, mode);
                if (found.Count > 0)
                    return found;
            }

            return new List<DetectedDefect>();
        }

        /// <summary>差分圖上單次分割：mode 越大越敏感（更小閾值、更小面積門檻）。</summary>
        private List<DetectedDefect> HalconSegmentDifferenceRegions(
            HObject ho_DiffReduced,
            int width,
            int height,
            int segmentMode)
        {
            var list = new List<DetectedDefect>();
            HObject ho_DiffBin = null;
            HObject ho_Opened = null;
            HObject ho_ConnectedRegions = null;
            HObject ho_FilteredRegions = null;

            try
            {
                switch (segmentMode)
                {
                    case 0:
                        HOperatorSet.BinaryThreshold(ho_DiffReduced, out ho_DiffBin, "max_separability", "light", out _);
                        HOperatorSet.OpeningCircle(ho_DiffBin, out ho_Opened, 1.5);
                        break;
                    case 1:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 12, 255);
                        HOperatorSet.OpeningCircle(ho_DiffBin, out ho_Opened, 1.2);
                        break;
                    case 2:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 8, 255);
                        HOperatorSet.OpeningCircle(ho_DiffBin, out ho_Opened, 1.0);
                        break;
                    case 3:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 6, 255);
                        HOperatorSet.OpeningCircle(ho_DiffBin, out ho_Opened, 0.5);
                        break;
                    case 4:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 5, 255);
                        HOperatorSet.OpeningCircle(ho_DiffBin, out ho_Opened, 0.5);
                        break;
                    case 5:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 4, 255);
                        ho_Opened = ho_DiffBin;
                        ho_DiffBin = null;
                        break;
                    default:
                        HOperatorSet.Threshold(ho_DiffReduced, out ho_DiffBin, 3, 255);
                        ho_Opened = ho_DiffBin;
                        ho_DiffBin = null;
                        break;
                }

                HOperatorSet.Connection(ho_Opened, out ho_ConnectedRegions);

                double minArea = segmentMode switch
                {
                    <= 1 => Math.Max(75, width * height * 3.2e-5),
                    <= 3 => Math.Max(50, width * height * 2.2e-5),
                    _ => Math.Max(28, width * height * 1.2e-5)
                };
                double maxArea = Math.Min(width * height * 0.12, 180000);
                double maxSide = Math.Max(width, height) * 0.48;

                HObject ho_AreaFilt = null;
                HObject ho_WidthFilt = null;
                HOperatorSet.SelectShape(ho_ConnectedRegions, out ho_AreaFilt, "area", "and", minArea, maxArea);
                HOperatorSet.SelectShape(ho_AreaFilt, out ho_WidthFilt, "width", "and", 1, maxSide);
                ho_AreaFilt.Dispose();
                HOperatorSet.SelectShape(ho_WidthFilt, out ho_FilteredRegions, "height", "and", 1, maxSide);
                ho_WidthFilt.Dispose();

                HOperatorSet.SmallestRectangle2(ho_FilteredRegions, out HTuple hv_Row, out HTuple hv_Column, out _, out HTuple hv_W, out HTuple hv_H);
                HOperatorSet.AreaCenter(ho_FilteredRegions, out HTuple hv_Area, out _, out _);

                for (int i = 0; i < hv_Row.Length; i++)
                {
                    double row = hv_Row[i].D;
                    double col = hv_Column[i].D;
                    double w = hv_W[i].D * 2;
                    double h = hv_H[i].D * 2;
                    double area = hv_Area[i].D;

                    int x1 = Math.Max(0, (int)(col - w / 2));
                    int y1 = Math.Max(0, (int)(row - h / 2));
                    int x2 = Math.Min(width, (int)(col + w / 2));
                    int y2 = Math.Min(height, (int)(row + h / 2));

                    DefectType defectType = ClassifyDefectByArea(area, w, h);

                    list.Add(new DetectedDefect
                    {
                        DefectType = defectType,
                        DefectTypeName = defectType.ToString(),
                        BoundingBox = new List<Point>
                        {
                            new Point(x1, y1),
                            new Point(x2, y2)
                        },
                        Confidence = CalculateHalconDefectConfidence(area, width * height, isReferenceDiff: true),
                        Color = GetDefectColor(defectType)
                    });
                }
            }
            finally
            {
                if (ho_DiffBin != null)
                    ho_DiffBin.Dispose();
                ho_Opened?.Dispose();
                ho_ConnectedRegions?.Dispose();
                ho_FilteredRegions?.Dispose();
            }

            return list;
        }

        /// <summary>
        /// 將參考灰度按待測圖的均值與對比度做仿射變換（gray' = mult·gray + add），減輕整體亮度/對比差。
        /// </summary>
        private static HObject HalconMatchReferenceGrayscale(HObject ho_TestGray, HObject ho_RefGray, int width, int height)
        {
            HObject ho_Roi = null;
            try
            {
                if (width < 2 || height < 2)
                {
                    HOperatorSet.CopyImage(ho_RefGray, out HObject copy);
                    return copy;
                }

                HOperatorSet.GenRectangle1(out ho_Roi, 0, 0, height - 1, width - 1);
                HOperatorSet.Intensity(ho_Roi, ho_TestGray, out HTuple meanT, out HTuple devT);
                HOperatorSet.Intensity(ho_Roi, ho_RefGray, out HTuple meanR, out HTuple devR);

                double mT = meanT.Length > 0 ? meanT[0].D : 128.0;
                double mR = meanR.Length > 0 ? meanR[0].D : 128.0;
                double sT = devT.Length > 0 ? Math.Max(devT[0].D, 3.0) : 10.0;
                double sR = devR.Length > 0 ? Math.Max(devR[0].D, 3.0) : 10.0;

                double mult = Math.Clamp(sT / sR, 0.45, 2.8);
                double add = mT - mult * mR;
                add = Math.Clamp(add, -80.0, 80.0);

                HOperatorSet.ScaleImage(ho_RefGray, out HObject hoOut, mult, add);
                return hoOut;
            }
            catch
            {
                HOperatorSet.CopyImage(ho_RefGray, out HObject copy);
                return copy;
            }
            finally
            {
                ho_Roi?.Dispose();
            }
        }

        private static List<DetectedDefect> MergeOverlappingHalconDefects(List<DetectedDefect> input, double iouThreshold)
        {
            if (input == null || input.Count < 2)
                return input ?? new List<DetectedDefect>();

            static bool TryGetBox(DetectedDefect d, out double x1, out double y1, out double x2, out double y2)
            {
                x1 = y1 = x2 = y2 = 0;
                if (d.BoundingBox == null || d.BoundingBox.Count < 2)
                    return false;
                x1 = d.BoundingBox[0].X;
                y1 = d.BoundingBox[0].Y;
                x2 = d.BoundingBox[1].X;
                y2 = d.BoundingBox[1].Y;
                if (x2 < x1)
                    (x1, x2) = (x2, x1);
                if (y2 < y1)
                    (y1, y2) = (y2, y1);
                return true;
            }

            static double IoU(DetectedDefect a, DetectedDefect b)
            {
                if (!TryGetBox(a, out var ax1, out var ay1, out var ax2, out var ay2))
                    return 0;
                if (!TryGetBox(b, out var bx1, out var by1, out var bx2, out var by2))
                    return 0;
                double ix1 = Math.Max(ax1, bx1);
                double iy1 = Math.Max(ay1, by1);
                double ix2 = Math.Min(ax2, bx2);
                double iy2 = Math.Min(ay2, by2);
                double iw = Math.Max(0, ix2 - ix1);
                double ih = Math.Max(0, iy2 - iy1);
                double inter = iw * ih;
                double aa = Math.Max(0, ax2 - ax1) * Math.Max(0, ay2 - ay1);
                double ba = Math.Max(0, bx2 - bx1) * Math.Max(0, by2 - by1);
                return inter / (aa + ba - inter + 1e-6);
            }

            static double BoxArea(DetectedDefect d) =>
                TryGetBox(d, out var x1, out var y1, out var x2, out var y2)
                    ? Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1)
                    : 0;

            var sorted = input.OrderByDescending(BoxArea).ToList();
            var kept = new List<DetectedDefect>();
            foreach (var d in sorted)
            {
                if (kept.Any(k => IoU(k, d) >= iouThreshold))
                    continue;
                kept.Add(d);
            }

            return kept;
        }

        /// <summary>
        /// 頻域相位相關估計平移量（列、行），用於將參考灰度對齊到待測圖（緩解輕微位移）。
        /// </summary>
        private static bool TryEstimateTranslationPhaseCorrelate(
            string referenceImagePath,
            string testImagePath,
            int fullWidth,
            int fullHeight,
            out double shiftColumn,
            out double shiftRow)
        {
            shiftColumn = shiftRow = 0;
            try
            {
                using var refMat = Cv2.ImRead(referenceImagePath, ImreadModes.Grayscale);
                using var testMat = Cv2.ImRead(testImagePath, ImreadModes.Grayscale);
                if (refMat.Empty() || testMat.Empty())
                    return false;

                var maxSide = 640;
                var scale = Math.Min(1.0, maxSide / (double)Math.Max(1, Math.Max(fullWidth, fullHeight)));
                var sw = Math.Max(64, (int)Math.Round(fullWidth * scale));
                var sh = Math.Max(64, (int)Math.Round(fullHeight * scale));

                using var refS = new Mat();
                using var testS = new Mat();
                Cv2.Resize(refMat, refS, new OpenCvSharp.Size(sw, sh));
                Cv2.Resize(testMat, testS, new OpenCvSharp.Size(sw, sh));

                using var r32 = new Mat();
                using var t32 = new Mat();
                refS.ConvertTo(r32, MatType.CV_32FC1);
                testS.ConvertTo(t32, MatType.CV_32FC1);

                using var window = new Mat();
                var shift = Cv2.PhaseCorrelate(r32, t32, window, out var response);
                if (double.IsNaN(shift.X) || double.IsNaN(shift.Y) || response < 0.002 || double.IsNaN(response))
                    return false;

                shiftColumn = shift.X / scale;
                shiftRow = shift.Y / scale;

                var maxShift = Math.Max(32.0, Math.Min(fullWidth, fullHeight) * 0.10);
                shiftColumn = Math.Clamp(shiftColumn, -maxShift, maxShift);
                shiftRow = Math.Clamp(shiftRow, -maxShift, maxShift);

                return Math.Abs(shiftColumn) > 0.02 || Math.Abs(shiftRow) > 0.02;
            }
            catch
            {
                return false;
            }
        }

        private string FindReferenceImage(string imagePath)
        {
            string? directory = Path.GetDirectoryName(imagePath);
            if (string.IsNullOrEmpty(directory))
                return null;

            string fileName = Path.GetFileNameWithoutExtension(imagePath);

            string[] possibleSuffixes = { "_ref", "_reference", "_normal", "_ok", "_std", "_good" };
            string[] possibleExtensions = { ".jpg", ".jpeg", ".png", ".bmp" };

            // 成對數據：xxx_defect / xxx_bad ↔ xxx_normal（或 _good、_ok）好板，與訓練集 VOC 命名一致
            foreach (var pair in new[] { ("_defect", "_normal"), ("_defect", "_good"), ("_defect", "_ok"),
                     ("_bad", "_normal"), ("_bad", "_good"), ("_bad", "_ok") })
            {
                if (!fileName.EndsWith(pair.Item1, StringComparison.OrdinalIgnoreCase))
                    continue;
                string prefix = fileName[..^pair.Item1.Length];
                string refStem = prefix + pair.Item2;
                foreach (string ext in possibleExtensions)
                {
                    string refPath = Path.Combine(directory, refStem + ext);
                    if (File.Exists(refPath))
                        return refPath;
                }
            }

            foreach (string suffix in possibleSuffixes)
            {
                foreach (string ext in possibleExtensions)
                {
                    string refPath = Path.Combine(directory, fileName + suffix + ext);
                    if (File.Exists(refPath))
                    {
                        return refPath;
                    }
                }
            }

            string refDir = Path.Combine(directory, "reference");
            if (Directory.Exists(refDir))
            {
                foreach (string ext in possibleExtensions)
                {
                    string refPath = Path.Combine(refDir, fileName + ext);
                    if (File.Exists(refPath))
                    {
                        return refPath;
                    }
                }

                foreach (var pair in new[] { ("_defect", "_normal"), ("_defect", "_good"), ("_bad", "_normal") })
                {
                    if (!fileName.EndsWith(pair.Item1, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string prefix = fileName[..^pair.Item1.Length];
                    string refStem = prefix + pair.Item2;
                    foreach (string ext in possibleExtensions)
                    {
                        string refPath = Path.Combine(refDir, refStem + ext);
                        if (File.Exists(refPath))
                            return refPath;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// 無參考圖時：用大窗口均值近似背景，取與背景的絕對差做閾值分割；比對整張圖 binary「亮區」更能少報銅箔/絲印為「缺陷」。
        /// 若實際產線有 golden board：同目錄下可提供與待測圖成對的好板（如 xxx_defect ↔ xxx_normal），或同名加 *_ref 等後綴。
        /// </summary>
        private async Task<List<DetectedDefect>> DetectWithHalconSimple(string imagePath)
        {
            var defects = new List<DetectedDefect>();

            HObject ho_Image = null;
            HObject ho_GrayImage = null;
            HObject ho_SmoothGray = null;
            HObject ho_Mean = null;
            HObject ho_Diff = null;
            HObject ho_AbsDiff = null;
            HObject ho_Region = null;
            HObject ho_Opened = null;
            HObject ho_ConnectedRegions = null;
            HObject ho_FilteredRegions = null;

            try
            {
                HOperatorSet.GenEmptyObj(out ho_Image);
                HOperatorSet.GenEmptyObj(out ho_GrayImage);
                HOperatorSet.GenEmptyObj(out ho_Mean);
                HOperatorSet.GenEmptyObj(out ho_Diff);
                HOperatorSet.GenEmptyObj(out ho_AbsDiff);
                HOperatorSet.GenEmptyObj(out ho_Region);
                HOperatorSet.GenEmptyObj(out ho_Opened);
                HOperatorSet.GenEmptyObj(out ho_ConnectedRegions);
                HOperatorSet.GenEmptyObj(out ho_FilteredRegions);

                HOperatorSet.ReadImage(out ho_Image, imagePath);

                HTuple hv_Width, hv_Height;
                HOperatorSet.GetImageSize(ho_Image, out hv_Width, out hv_Height);
                int width = hv_Width.I;
                int height = hv_Height.I;

                HOperatorSet.Rgb1ToGray(ho_Image, out ho_GrayImage);
                HOperatorSet.GaussImage(ho_GrayImage, out ho_SmoothGray, 3);

                var meanMask = Math.Min(51, Math.Max(15, (Math.Min(width, height) / 18) | 1));
                HOperatorSet.MeanImage(ho_SmoothGray, out ho_Mean, meanMask, meanMask);
                HOperatorSet.SubImage(ho_SmoothGray, ho_Mean, out ho_Diff, 1.0, 0);
                HOperatorSet.AbsImage(ho_Diff, out ho_AbsDiff);

                var diffThresh = Math.Max(11.0, Math.Min(34.0, meanMask * 0.34));
                HOperatorSet.Threshold(ho_AbsDiff, out ho_Region, diffThresh, 255);

                var openW = Math.Max(2, meanMask / 12);
                HOperatorSet.OpeningRectangle1(ho_Region, out ho_Opened, openW, openW);
                HOperatorSet.Connection(ho_Opened, out ho_ConnectedRegions);

                var minArea = Math.Max(140.0, width * height * 4.5e-5);
                var maxArea = Math.Min(width * height * 0.08, 120000.0);
                HOperatorSet.SelectShape(ho_ConnectedRegions, out ho_FilteredRegions, "area", "and", minArea, maxArea);

                HTuple hv_Row, hv_Column, hv_W, hv_H, hv_Area;
                HOperatorSet.SmallestRectangle2(ho_FilteredRegions, out hv_Row, out hv_Column, out _, out hv_W, out hv_H);
                HOperatorSet.AreaCenter(ho_FilteredRegions, out hv_Area, out _, out _);

                for (int i = 0; i < hv_Row.Length; i++)
                {
                    double row = hv_Row[i].D;
                    double col = hv_Column[i].D;
                    double w = hv_W[i].D * 2;
                    double h = hv_H[i].D * 2;
                    double area = hv_Area[i].D;

                    int x1 = Math.Max(0, (int)(col - w / 2));
                    int y1 = Math.Max(0, (int)(row - h / 2));
                    int x2 = Math.Min(width, (int)(col + w / 2));
                    int y2 = Math.Min(height, (int)(row + h / 2));

                    DefectType defectType = ClassifyDefectByArea(area, w, h);
                    string defectTypeName = defectType.ToString();

                    defects.Add(new DetectedDefect
                    {
                        DefectType = defectType,
                        DefectTypeName = defectTypeName,
                        BoundingBox = new List<Point>
                        {
                            new Point(x1, y1),
                            new Point(x2, y2)
                        },
                        Confidence = CalculateHalconDefectConfidence(area, width * height, isReferenceDiff: false),
                        Color = GetDefectColor(defectType)
                    });
                }

                defects = MergeOverlappingHalconDefects(defects, iouThreshold: 0.4);
            }
            finally
            {
                ho_Image?.Dispose();
                ho_GrayImage?.Dispose();
                ho_SmoothGray?.Dispose();
                ho_Mean?.Dispose();
                ho_Diff?.Dispose();
                ho_AbsDiff?.Dispose();
                ho_Region?.Dispose();
                ho_Opened?.Dispose();
                ho_ConnectedRegions?.Dispose();
                ho_FilteredRegions?.Dispose();
            }

            return await Task.FromResult(defects);
        }

        private DefectType ClassifyDefectByArea(double area, double width, double height)
        {
            double aspectRatio = Math.Max(width, height) / Math.Min(width, height);

            if (area < 100)
            {
                return DefectType.Crack;
            }
            else if (area < 500)
            {
                return DefectType.SolderBall;
            }
            else if (aspectRatio > 3)
            {
                return DefectType.OpenCircuit;
            }
            else if (area > 2000)
            {
                return DefectType.ComponentMissing;
            }
            else
            {
                return DefectType.Short;
            }
        }

        private float CalculateConfidence(double defectArea, double imageArea)
        {
            double ratio = defectArea / imageArea;
            double confidence = 0.7 + ratio * 10;
            return (float)Math.Round(Math.Min(0.99, confidence), 2);
        }

        /// <summary>Halcon 差分/無參考分支的置信度（仍為啟發式，僅供排序與閾值參考）。</summary>
        private static float CalculateHalconDefectConfidence(double defectArea, double imageArea, bool isReferenceDiff)
        {
            double ratio = defectArea / Math.Max(imageArea, 1.0);
            double baseConf = isReferenceDiff ? 0.62 : 0.58;
            double boost = isReferenceDiff ? 14.0 : 10.0;
            double confidence = baseConf + ratio * boost;
            return (float)Math.Round(Math.Min(0.97, confidence), 2);
        }

        private async Task<List<DetectedDefect>> DetectWithYOLO(string imagePath)
        {
            var defects = new List<DetectedDefect>();

            if (_onnxSession == null)
            {
                await LoadYOLOModelAsync();
            }

            if (_onnxSession == null)
            {
                return defects;
            }

            try
            {
                using var mat = await Task.Run(() => Cv2.ImRead(imagePath, ImreadModes.Color)).ConfigureAwait(false);
                if (mat.Empty())
                    return defects;

                var (inputTensor, scale, padX, padY) = PreprocessMat(mat);

                var inputName = _onnxSession.InputMetadata.Keys.First();
                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor(inputName, inputTensor)
                };

                using var outputs = await Task.Run(() => _onnxSession.Run(inputs)).ConfigureAwait(false);

                var outputTensor = PickLargestRank3Output(outputs);
                if (outputTensor != null)
                    defects = PostprocessOutput(outputTensor, scale, padX, padY, mat.Width, mat.Height);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"YOLO检测错误: {ex.Message}");
            }

            return defects;
        }

        private async Task LoadYOLOModelAsync()
        {
            await Task.Run(() => LoadYOLOModel());
        }

        private void LoadYOLOModel(string modelPath = null)
        {
            _classNames = (string[])PcbVocYoloDataset.DefaultClassNames.Clone();

            string path = modelPath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yolov8n.onnx");
            if (File.Exists(path))
            {
                try
                {
                    _onnxSession?.Dispose();
                    
                    var sessionOptions = new SessionOptions();
                    sessionOptions.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
                    sessionOptions.AppendExecutionProvider_CPU();
                    
                    _onnxSession = new InferenceSession(path, sessionOptions);
                    _yoloModelLoaded = true;
                    _currentModelPath = path;
                    _currentModelName = Path.GetFileNameWithoutExtension(path);

                    TryApplyOnnxInputSize(_onnxSession);
                }
                catch (Exception ex)
                {
                    _yoloModelLoaded = false;
                    System.Diagnostics.Debug.WriteLine($"加载YOLO模型失败: {ex.Message}");
                }
            }
            else
            {
                _yoloModelLoaded = false;
            }
        }

        private void TryApplyOnnxInputSize(InferenceSession session)
        {
            try
            {
                foreach (var meta in session.InputMetadata.Values)
                {
                    var dims = meta.Dimensions;
                    if (dims == null || dims.Length < 4)
                        continue;
                    var h = dims[2];
                    var w = dims[3];
                    if (h > 0 && w > 0)
                    {
                        _inputHeight = (int)h;
                        _inputWidth = (int)w;
                        return;
                    }
                }
            }
            catch
            {
                // 保留建構時的 640
            }
        }

        public void LoadYOLOModelFromPath(string modelPath)
        {
            LoadYOLOModel(modelPath);
        }

        private (Tensor<float>, float, float, float) PreprocessImage(Bitmap image)
        {
            if (image.Width <= 0 || image.Height <= 0)
            {
                throw new ArgumentException("图片尺寸无效");
            }

            float scaleX = (float)_inputWidth / image.Width;
            float scaleY = (float)_inputHeight / image.Height;
            float scale = Math.Min(scaleX, scaleY);

            int newWidth = Math.Max(1, (int)(image.Width * scale));
            int newHeight = Math.Max(1, (int)(image.Height * scale));

            float padX = (_inputWidth - newWidth) / 2f;
            float padY = (_inputHeight - newHeight) / 2f;

            using var resizedImage = new Bitmap(newWidth, newHeight);
            using (var g = Graphics.FromImage(resizedImage))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, 0, 0, newWidth, newHeight);
            }

            var tensor = new DenseTensor<float>(new[] { 1, 3, _inputHeight, _inputWidth });

            var bitmapData = resizedImage.LockBits(
                new Rectangle(0, 0, newWidth, newHeight),
                ImageLockMode.ReadOnly,
                PixelFormat.Format24bppRgb);

            try
            {
                var ptr = bitmapData.Scan0;
                var bytes = new byte[bitmapData.Stride * newHeight];
                Marshal.Copy(ptr, bytes, 0, bytes.Length);

                for (int y = 0; y < _inputHeight; y++)
                {
                    for (int x = 0; x < _inputWidth; x++)
                    {
                        float r = 0, g = 0, b = 0;

                        if (x >= padX && x < padX + newWidth && y >= padY && y < padY + newHeight)
                        {
                            int xx = (int)(x - padX);
                            int yy = (int)(y - padY);
                            int idx = yy * bitmapData.Stride + xx * 3;
                            b = bytes[idx] / 255f;
                            g = bytes[idx + 1] / 255f;
                            r = bytes[idx + 2] / 255f;
                        }

                        tensor[0, 0, y, x] = r;
                        tensor[0, 1, y, x] = g;
                        tensor[0, 2, y, x] = b;
                    }
                }
            }
            finally
            {
                resizedImage.UnlockBits(bitmapData);
            }

            return (tensor, scale, padX, padY);
        }

        /// <summary>以 OpenCV 讀圖後做 letterbox，避免索引色點陣圖在 GDI+ 上無法縮放。</summary>
        private (DenseTensor<float>, float, float, float) PreprocessMat(Mat bgr)
        {
            if (bgr.Width <= 0 || bgr.Height <= 0)
                throw new ArgumentException("图片尺寸无效");

            float scaleX = (float)_inputWidth / bgr.Width;
            float scaleY = (float)_inputHeight / bgr.Height;
            float scale = Math.Min(scaleX, scaleY);

            int newWidth = Math.Max(1, (int)(bgr.Width * scale));
            int newHeight = Math.Max(1, (int)(bgr.Height * scale));

            float padX = (_inputWidth - newWidth) / 2f;
            float padY = (_inputHeight - newHeight) / 2f;

            using var resized = new Mat();
            Cv2.Resize(bgr, resized, new OpenCvSharp.Size(newWidth, newHeight));

            var tensor = new DenseTensor<float>(new[] { 1, 3, _inputHeight, _inputWidth });

            for (int y = 0; y < _inputHeight; y++)
            {
                for (int x = 0; x < _inputWidth; x++)
                {
                    float r = 0, g = 0, b = 0;
                    if (x >= padX && x < padX + newWidth && y >= padY && y < padY + newHeight)
                    {
                        int xx = (int)(x - padX);
                        int yy = (int)(y - padY);
                        var px = resized.At<Vec3b>(yy, xx);
                        b = px.Item0 / 255f;
                        g = px.Item1 / 255f;
                        r = px.Item2 / 255f;
                    }

                    tensor[0, 0, y, x] = r;
                    tensor[0, 1, y, x] = g;
                    tensor[0, 2, y, x] = b;
                }
            }

            return (tensor, scale, padX, padY);
        }

        private static float Sigmoid(float x)
        {
            x = Math.Clamp(x, -80f, 80f);
            return 1f / (1f + (float)Math.Exp(-x));
        }

        /// <summary>多輸出 ONNX 時取元素最多的 3 維張量作為檢測頭（避免誤用 mask 等小張量）。</summary>
        private static Tensor<float>? PickLargestRank3Output(IEnumerable<DisposableNamedOnnxValue> outputs)
        {
            Tensor<float>? best = null;
            long bestElements = 0;
            foreach (var o in outputs)
            {
                Tensor<float>? t;
                try
                {
                    t = o.AsTensor<float>();
                }
                catch
                {
                    continue;
                }

                if (t == null || t.Dimensions.Length != 3)
                    continue;
                long n = 1;
                for (var i = 0; i < t.Dimensions.Length; i++)
                    n *= t.Dimensions[i];
                if (n > bestElements)
                {
                    bestElements = n;
                    best = t;
                }
            }

            return best;
        }

        /// <summary>
        /// YOLOv8 / v11 ONNX 常見輸出為 [1, 4+nc, num_anchors]（特徵在維度 1），舊版誤解為 [1, num_anchors, 4+nc] 會導致框線完全錯亂。
        /// </summary>
        private List<DetectedDefect> PostprocessOutput(Tensor<float> output, float scale, float padX, float padY, int originalWidth, int originalHeight)
        {
            var defects = new List<DetectedDefect>();
            if (_classNames == null || _classNames.Length == 0)
                return defects;

            var dims = output.Dimensions.ToArray();
            if (dims.Length != 3)
                return defects;

            int d1 = dims[1];
            int d2 = dims[2];

            // 特徵維度為 4+nc（通常 <= 128），另一維為大量 anchor
            bool dim1IsFeatures = d1 <= 128 && d2 > d1 * 10;
            bool dim2IsFeatures = d2 <= 128 && d1 > d2 * 10;

            var boxes = new List<float[]>();
            var scores = new List<float>();
            var classes = new List<int>();

            if (dim1IsFeatures && !dim2IsFeatures)
            {
                int nc = d1 - 4;
                if (nc <= 0)
                    return defects;

                int numPred = d2;
                for (int i = 0; i < numPred; i++)
                {
                    float xc = output[0, 0, i];
                    float yc = output[0, 1, i];
                    float bw = output[0, 2, i];
                    float bh = output[0, 3, i];

                    float maxAbsLogit = 0f;
                    for (int c = 0; c < nc; c++)
                        maxAbsLogit = Math.Max(maxAbsLogit, Math.Abs(output[0, 4 + c, i]));
                    if (maxAbsLogit < 1e-4f)
                        continue;

                    int bestCls = 0;
                    float bestScore = 0f;
                    for (int c = 0; c < nc; c++)
                    {
                        float s = Sigmoid(output[0, 4 + c, i]);
                        if (s > bestScore)
                        {
                            bestScore = s;
                            bestCls = c;
                        }
                    }

                    if (bestScore < _confidenceThreshold)
                        continue;

                    float x1 = xc - bw / 2f;
                    float y1 = yc - bh / 2f;
                    float x2 = xc + bw / 2f;
                    float y2 = yc + bh / 2f;

                    boxes.Add(new[] { x1, y1, x2, y2 });
                    scores.Add(bestScore);
                    classes.Add(bestCls);
                }
            }
            else if (dim2IsFeatures && !dim1IsFeatures)
            {
                int nc = d2 - 4;
                if (nc <= 0)
                    return defects;

                int numPred = d1;
                for (int i = 0; i < numPred; i++)
                {
                    float xc = output[0, i, 0];
                    float yc = output[0, i, 1];
                    float bw = output[0, i, 2];
                    float bh = output[0, i, 3];

                    float maxAbsLogit = 0f;
                    for (int c = 0; c < nc; c++)
                        maxAbsLogit = Math.Max(maxAbsLogit, Math.Abs(output[0, i, 4 + c]));
                    if (maxAbsLogit < 1e-4f)
                        continue;

                    int bestCls = 0;
                    float bestScore = 0f;
                    for (int c = 0; c < nc; c++)
                    {
                        float s = Sigmoid(output[0, i, 4 + c]);
                        if (s > bestScore)
                        {
                            bestScore = s;
                            bestCls = c;
                        }
                    }

                    if (bestScore < _confidenceThreshold)
                        continue;

                    float x1 = xc - bw / 2f;
                    float y1 = yc - bh / 2f;
                    float x2 = xc + bw / 2f;
                    float y2 = yc + bh / 2f;

                    boxes.Add(new[] { x1, y1, x2, y2 });
                    scores.Add(bestScore);
                    classes.Add(bestCls);
                }
            }
            else
            {
                return defects;
            }

            var indices = NMS(boxes, scores, _nmsThreshold);

            foreach (var idx in indices)
            {
                var box = boxes[idx];
                float x1 = (box[0] - padX) / scale;
                float y1 = (box[1] - padY) / scale;
                float x2 = (box[2] - padX) / scale;
                float y2 = (box[3] - padY) / scale;

                x1 = Math.Max(0, x1);
                y1 = Math.Max(0, y1);
                x2 = Math.Min(originalWidth, x2);
                y2 = Math.Min(originalHeight, y2);

                var area = Math.Max(0f, x2 - x1) * Math.Max(0f, y2 - y1);
                if (area < 16f)
                    continue;

                int cls = classes[idx];
                string defectTypeName = _classNames[Math.Min(cls, _classNames.Length - 1)];
                var defectType = PcbVocYoloDataset.MapClassNameToDefectType(defectTypeName);

                defects.Add(new DetectedDefect
                {
                    DefectType = defectType,
                    DefectTypeName = defectTypeName,
                    BoundingBox = new List<Point>
                    {
                        new Point((int)x1, (int)y1),
                        new Point((int)x2, (int)y2)
                    },
                    Confidence = (float)Math.Round(scores[idx], 2),
                    Color = GetDefectColor(defectType)
                });
            }

            return defects;
        }

        private List<int> NMS(List<float[]> boxes, List<float> scores, float threshold)
        {
            var indices = Enumerable.Range(0, boxes.Count).ToList();
            var sortedIndices = indices.OrderByDescending(i => scores[i]).ToList();

            var keep = new List<int>();

            while (sortedIndices.Count > 0)
            {
                int i = sortedIndices[0];
                keep.Add(i);
                sortedIndices.RemoveAt(0);

                for (int j = sortedIndices.Count - 1; j >= 0; j--)
                {
                    float iou = CalculateIOU(boxes[i], boxes[sortedIndices[j]]);
                    if (iou > threshold)
                    {
                        sortedIndices.RemoveAt(j);
                    }
                }
            }

            return keep;
        }

        private float CalculateIOU(float[] box1, float[] box2)
        {
            float x1 = Math.Max(box1[0], box2[0]);
            float y1 = Math.Max(box1[1], box2[1]);
            float x2 = Math.Min(box1[2], box2[2]);
            float y2 = Math.Min(box1[3], box2[3]);

            float intersection = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
            float area1 = (box1[2] - box1[0]) * (box1[3] - box1[1]);
            float area2 = (box2[2] - box2[0]) * (box2[3] - box2[1]);

            return intersection / (area1 + area2 - intersection);
        }

        private string GetDefectColor(DefectType type)
        {
            var colors = new Dictionary<DefectType, string>
            {
                { DefectType.MissingHole, "#FF0000" },
                { DefectType.MouseBite, "#FFA500" },
                { DefectType.OpenCircuit, "#00FF00" },
                { DefectType.Short, "#0000FF" },
                { DefectType.Spur, "#FF00FF" },
                { DefectType.CopperExposure, "#00FFFF" },
                { DefectType.SolderBall, "#808080" },
                { DefectType.SolderBridge, "#800080" },
                { DefectType.ComponentMissing, "#808000" },
                { DefectType.ComponentMisalignment, "#008080" },
                { DefectType.Tombstone, "#FFD700" },
                { DefectType.LiftedLead, "#FF69B4" },
                { DefectType.ColdSolder, "#7CFC00" },
                { DefectType.SolderSplash, "#FF4500" },
                { DefectType.Contamination, "#9370DB" },
                { DefectType.Crack, "#2F4F4F" },
                { DefectType.Delamination, "#FFB6C1" },
                { DefectType.Warpage, "#00CED1" }
            };
            return colors.TryGetValue(type, out var color) ? color : "#FF0000";
        }
    }
}
