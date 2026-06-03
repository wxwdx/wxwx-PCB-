using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Mvvm;
using PCB_Detection_WPF.Core.Models;
using PCB_Detection_WPF.Core.Paths;
using PCB_Detection_WPF.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCB_Detection_WPF.Modules.Detection.ViewModels
{
    public class DetectionViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogService;
        private readonly IDetectionService _detectionService;

        private List<string> _detectionMethods = new List<string> { "OpenCV", "Halcon", "YOLO" };
        private string _selectedDetectionMethod = "YOLO";
        private double _confidenceThreshold = 0.55;
        private double _nmsThreshold = 0.45;
        private double _evalIouThreshold = 0.5;
        private double _evalMinConfidence = 0.25;
        private bool _halconReferenceTranslationAlign = true;
        private ObservableCollection<ImageData> _imageList = new ObservableCollection<ImageData>();
        private string? _detectionExportRoot;
        private ImageData _selectedImage;
        private List<DetectedDefect> _detectionResults = new List<DetectedDefect>();
        private bool _isDetecting = false;
        private double _progress = 0;
        private string _statusMessage = "就绪";
        private string _detectionMethodInfo = "";
        private string _totalDefects = "检测缺陷数: 0";
        private string _defectDistribution = "";
        private string _processingTime = "处理时间: 0ms";
        private string _averageConfidence = "平均置信度: 0%";
        private string _evaluationSummary = "与标注对比: 点击「对比 VOC 标注」，或勾选工具栏「检测后对比人工标注」。";
        private bool _autoDetectEnabled = true;
        /// <summary>檢測結束後用緩存結果與 VOC 人工標註對比（不重複推理）。</summary>
        private bool _compareWithGroundTruthAfterDetection;
        private string _currentModelName = "未加载模型";
        private BitmapSource _selectedImageBitmap;
        private double _selectedImageWidth;
        private double _selectedImageHeight;
        private List<ModelInfo> _modelList = new List<ModelInfo>();
        private ModelInfo _selectedModel;
        private readonly ModelDatabaseService _modelDatabase;

        public List<string> DetectionMethods
        {
            get => _detectionMethods;
            set => SetProperty(ref _detectionMethods, value);
        }

        public string SelectedDetectionMethod
        {
            get => _selectedDetectionMethod;
            set => SetProperty(ref _selectedDetectionMethod, value);
        }

        public double ConfidenceThreshold
        {
            get => _confidenceThreshold;
            set
            {
                if (SetProperty(ref _confidenceThreshold, value))
                    ApplyYoloThresholds();
            }
        }

        public double NmsThreshold
        {
            get => _nmsThreshold;
            set
            {
                if (SetProperty(ref _nmsThreshold, value))
                    ApplyYoloThresholds();
            }
        }

        /// <summary>VOC 對比評估時 IoU 達標閾值（與 DEEP_ALL 檢測庫測試中的匹配準則類似，此處由你指定）。</summary>
        public double EvalIouThreshold
        {
            get => _evalIouThreshold;
            set => SetProperty(ref _evalIouThreshold, value);
        }

        /// <summary>對比評估時預測框最低置信度（可低於推理閾值，用於看召回）。</summary>
        public double EvalMinConfidence
        {
            get => _evalMinConfidence;
            set => SetProperty(ref _evalMinConfidence, value);
        }

        /// <summary>Halcon 有參考圖時是否先做平移對齊（DEEP_ALL 的 ImageComparatorTools 在 DLL 內做更完整對齊+蒙版）。</summary>
        public bool HalconReferenceTranslationAlign
        {
            get => _halconReferenceTranslationAlign;
            set
            {
                if (SetProperty(ref _halconReferenceTranslationAlign, value))
                    _detectionService.SetHalconReferenceTranslationAlign(value);
            }
        }

        /// <summary>與目前選中圖對齊的檢測框（避免列表切換後仍顯示上一張的框）。</summary>
        public IEnumerable<DetectedDefect> SelectedOverlayDefects =>
            SelectedImage?.CachedDetections ?? Enumerable.Empty<DetectedDefect>();

        /// <summary>VOC 人工標註（虛線）。</summary>
        public IEnumerable<DetectedDefect> SelectedGroundTruthDefects =>
            SelectedImage?.GroundTruthDetections ?? Enumerable.Empty<DetectedDefect>();

        public ObservableCollection<ImageData> ImageList
        {
            get => _imageList;
            set => SetProperty(ref _imageList, value);
        }

        public ImageData SelectedImage
        {
            get => _selectedImage;
            set
            {
                if (SetProperty(ref _selectedImage, value))
                {
                    if (value != null)
                    {
                        LoadImage(value.FilePath);
                        LoadGroundTruthForImage(value);
                        OnPropertyChanged(nameof(SelectedOverlayDefects));
                        OnPropertyChanged(nameof(SelectedGroundTruthDefects));

                        if (_autoDetectEnabled && !_isDetecting)
                        {
                            Task.Run(() => DetectSelectedImageAsync(value));
                        }
                    }
                    else
                    {
                        SelectedImageBitmap = null;
                        SelectedImageWidth = 0;
                        SelectedImageHeight = 0;
                        OnPropertyChanged(nameof(SelectedOverlayDefects));
                        OnPropertyChanged(nameof(SelectedGroundTruthDefects));
                    }
                }
            }
        }

        private void LoadImage(string filePath)
        {
            if (File.Exists(filePath))
            {
                using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    
                    SelectedImageBitmap = bitmap;
                    SelectedImageWidth = bitmap.PixelWidth;
                    SelectedImageHeight = bitmap.PixelHeight;
                }
            }
        }

        public bool AutoDetectEnabled
        {
            get => _autoDetectEnabled;
            set => SetProperty(ref _autoDetectEnabled, value);
        }

        /// <summary>勾選後，每次檢測完成自動與 Annotations 同名 XML 對比並更新右側「與標註對比」摘要（僅統計含至少一個標註框的圖）。</summary>
        public bool CompareWithGroundTruthAfterDetection
        {
            get => _compareWithGroundTruthAfterDetection;
            set => SetProperty(ref _compareWithGroundTruthAfterDetection, value);
        }

        public string CurrentModelName
        {
            get => _currentModelName;
            set => SetProperty(ref _currentModelName, value);
        }

        public BitmapSource SelectedImageBitmap
        {
            get => _selectedImageBitmap;
            set => SetProperty(ref _selectedImageBitmap, value);
        }

        public double SelectedImageWidth
        {
            get => _selectedImageWidth;
            set 
            {
                if (value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value))
                {
                    SetProperty(ref _selectedImageWidth, value);
                }
            }
        }

        public double SelectedImageHeight
        {
            get => _selectedImageHeight;
            set 
            {
                if (value >= 0 && !double.IsNaN(value) && !double.IsInfinity(value))
                {
                    SetProperty(ref _selectedImageHeight, value);
                }
            }
        }

        public List<ModelInfo> ModelList
        {
            get => _modelList;
            set => SetProperty(ref _modelList, value);
        }

        public ModelInfo SelectedModel
        {
            get => _selectedModel;
            set
            {
                if (SetProperty(ref _selectedModel, value) && value != null)
                {
                    LoadSelectedModel(value);
                }
            }
        }

        public List<DetectedDefect> DetectionResults
        {
            get => _detectionResults;
            set => SetProperty(ref _detectionResults, value);
        }

        public bool IsDetecting
        {
            get => _isDetecting;
            set => SetProperty(ref _isDetecting, value);
        }

        public double Progress
        {
            get => _progress;
            set => SetProperty(ref _progress, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public string DetectionMethodInfo
        {
            get => _detectionMethodInfo;
            set => SetProperty(ref _detectionMethodInfo, value);
        }

        public string TotalDefects
        {
            get => _totalDefects;
            set => SetProperty(ref _totalDefects, value);
        }

        public string DefectDistribution
        {
            get => _defectDistribution;
            set => SetProperty(ref _defectDistribution, value);
        }

        public string ProcessingTime
        {
            get => _processingTime;
            set => SetProperty(ref _processingTime, value);
        }

        public string AverageConfidence
        {
            get => _averageConfidence;
            set => SetProperty(ref _averageConfidence, value);
        }

        public string EvaluationSummary
        {
            get => _evaluationSummary;
            set => SetProperty(ref _evaluationSummary, value);
        }

        public DelegateCommand OpenImageCommand { get; }
        public DelegateCommand SelectModelCommand { get; }
        public DelegateCommand StartDetectionCommand { get; }
        public DelegateCommand StopDetectionCommand { get; }
        public DelegateCommand BatchDetectionCommand { get; }
        public DelegateCommand RefreshModelListCommand { get; }
        public DelegateCommand ExportVisualizationsCommand { get; }
        public DelegateCommand ClearImageSelectionCommand { get; }
        public DelegateCommand EvaluateAgainstVocCommand { get; }

        public DetectionViewModel(IDialogService dialogService, IDetectionService detectionService)
        {
            _dialogService = dialogService;
            _detectionService = detectionService;
            _modelDatabase = new ModelDatabaseService();

            OpenImageCommand = new DelegateCommand(OpenImage);
            SelectModelCommand = new DelegateCommand(SelectModel);
            StartDetectionCommand = new DelegateCommand(StartDetection);
            StopDetectionCommand = new DelegateCommand(StopDetection);
            BatchDetectionCommand = new DelegateCommand(BatchDetection);
            RefreshModelListCommand = new DelegateCommand(RefreshModelList);
            ExportVisualizationsCommand = new DelegateCommand(ExportVisualizations);
            ClearImageSelectionCommand = new DelegateCommand(() => SelectedImage = null);
            EvaluateAgainstVocCommand = new DelegateCommand(EvaluateAgainstVocGroundTruth);

            ApplyYoloThresholds();
            _detectionService.SetHalconReferenceTranslationAlign(HalconReferenceTranslationAlign);
            RefreshModelList();
        }

        private void ApplyYoloThresholds()
        {
            _detectionService.SetYoloInferenceThresholds((float)ConfidenceThreshold, (float)NmsThreshold);
        }

        private void ApplyEvaluationSummaryFromCache(IEnumerable<ImageData> images)
        {
            if (!CompareWithGroundTruthAfterDetection)
                return;

            void Apply()
            {
                var list = images.Where(i => i != null).ToList();
                if (list.Count == 0)
                    return;

                var items = list
                    .Select(i => (i.FilePath, (IReadOnlyList<DetectedDefect>?)i.CachedDetections))
                    .ToList();
                var summary = _detectionService.EvaluateCachedAgainstVocGroundTruth(
                    items, (float)EvalIouThreshold, (float)EvalMinConfidence);
                EvaluationSummary = summary.FormatLine();
            }

            var app = Application.Current;
            if (app?.Dispatcher.CheckAccess() == true)
                Apply();
            else
                app?.Dispatcher.Invoke(Apply);
        }

        private void LoadGroundTruthForImage(ImageData image)
        {
            var xml = VocAnnotationIo.FindGroundTruthXml(image.FilePath);
            image.GroundTruthDetections = xml != null
                ? VocAnnotationIo.ReadGroundTruthDetections(xml).ToList()
                : new List<DetectedDefect>();
        }

        private void ResetDetectionExportSession()
        {
            _detectionExportRoot = AppArtifactPaths.CreateDetectionRunDirectory();
        }

        private void EnsureDetectionExportSessionIfMissing()
        {
            if (string.IsNullOrEmpty(_detectionExportRoot))
                ResetDetectionExportSession();
        }

        private async Task PersistDetectionOutputsAsync(ImageData image, IReadOnlyList<DetectedDefect> predictions)
        {
            if (string.IsNullOrEmpty(_detectionExportRoot))
                return;
            var stem = Path.GetFileNameWithoutExtension(image.FilePath);
            var ext = Path.GetExtension(image.FilePath);
            if (string.IsNullOrEmpty(ext))
                ext = ".jpg";
            var xmlOut = Path.Combine(_detectionExportRoot, "xml", stem + "_pred.xml");
            var vizOut = Path.Combine(_detectionExportRoot, "viz", stem + "_viz" + ext);
            await _detectionService.SaveDetectionVocXmlAsync(image.FilePath, predictions, xmlOut);
            await _detectionService.SaveDetectionVisualizationAsync(image.FilePath, predictions, vizOut);
        }

        private void OpenImage()
        {
            var paths = _dialogService.ShowOpenFileDialogMulti("图像文件|*.jpg;*.png;*.bmp");
            if (!paths.Any())
                return;

            _detectionExportRoot = null;
            foreach (var path in paths)
            {
                ImageList.Add(new ImageData
                {
                    FilePath = path,
                    FileName = Path.GetFileName(path)
                });
            }

            SelectedImage = null;
        }

        private async void DetectSelectedImageAsync(ImageData image)
        {
            if (image == null || _isDetecting) return;

            IsDetecting = true;
            StatusMessage = $"正在使用{SelectedDetectionMethod}检测: {image.FileName}";

            var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);
            var result = await _detectionService.Detect(image.FilePath, method);

            image.CachedDetections = result.Defects.ToList();
            image.Annotations = result.Defects.Select(d => new DefectAnnotation
            {
                DefectType = d.DefectType,
                Points = d.BoundingBox.Select(p => new Core.Models.Point(p.X, p.Y)).ToList(),
                Color = d.Color
            }).ToList();
            image.HasDefects = result.Defects.Any();

            DetectionResults = result.Defects;
            IsDetecting = false;
            Progress = 100;

            OnPropertyChanged(nameof(SelectedOverlayDefects));
            UpdateStatistics(result);
            EnsureDetectionExportSessionIfMissing();
            await PersistDetectionOutputsAsync(image, result.Defects);
            StatusMessage = $"检测完成。结果已写入: {_detectionExportRoot}";
            ApplyEvaluationSummaryFromCache(new[] { image });
        }

        private void SelectModel()
        {
            var path = _dialogService.ShowOpenFileDialog("模型文件|*.pt;*.onnx;*.h5");
            if (!string.IsNullOrEmpty(path))
            {
                var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);
                _detectionService.LoadModel(path, method);
                DetectionMethodInfo = $"模型已加载: {System.IO.Path.GetFileName(path)}";
                UpdateCurrentModelInfo();
            }
        }

        private void UpdateCurrentModelInfo()
        {
            var service = _detectionService as Services.DetectionService;
            if (service != null)
            {
                CurrentModelName = service.CurrentModelName;
            }
        }

        private void RefreshModelList()
        {
            ModelList = _modelDatabase.GetAllModels();
            var activeModel = _modelDatabase.GetActiveModel();
            if (activeModel != null)
            {
                SelectedModel = ModelList.FirstOrDefault(m => m.Id == activeModel.Id);
                CurrentModelName = activeModel.Name;
            }
        }

        private void LoadSelectedModel(ModelInfo model)
        {
            if (model != null && File.Exists(model.Path))
            {
                string onnxPath = Path.ChangeExtension(model.Path, ".onnx");
                if (File.Exists(onnxPath))
                {
                    var service = _detectionService as Services.DetectionService;
                    if (service != null)
                    {
                        service.LoadYOLOModelFromPath(onnxPath);
                        _modelDatabase.SetModelAsActive(model.Id);
                        CurrentModelName = model.Name;
                        StatusMessage = $"已加载模型: {model.Name}";
                    }
                }
                else
                {
                    _dialogService.ShowWarning("警告", "模型文件不存在或格式不正确");
                }
            }
        }

        private async void StartDetection()
        {
            if (!ImageList.Any())
            {
                _dialogService.ShowWarning("警告", "请先添加图像");
                return;
            }

            UpdateCurrentModelInfo();

            IsDetecting = true;
            ResetDetectionExportSession();

            var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);

            if (SelectedImage != null)
            {
                StatusMessage = $"正在检测: {SelectedImage.FileName} … 输出: {_detectionExportRoot}";

                var result = await _detectionService.Detect(SelectedImage.FilePath, method);

                SelectedImage.CachedDetections = result.Defects.ToList();
                SelectedImage.Annotations = result.Defects.Select(d => new DefectAnnotation
                {
                    DefectType = d.DefectType,
                    Points = d.BoundingBox.Select(p => new Core.Models.Point(p.X, p.Y)).ToList(),
                    Color = d.Color
                }).ToList();
                SelectedImage.HasDefects = result.Defects.Any();

                DetectionResults = result.Defects;
                OnPropertyChanged(nameof(SelectedOverlayDefects));
                UpdateStatistics(result);
                await PersistDetectionOutputsAsync(SelectedImage, result.Defects);
                StatusMessage = $"检测完成（当前选中）。XML/Viz: {_detectionExportRoot}";
                ApplyEvaluationSummaryFromCache(new[] { SelectedImage });
            }
            else
            {
                StatusMessage = $"正在检测全部 {ImageList.Count} 张 … 输出: {_detectionExportRoot}";
                Progress = 0;

                var paths = ImageList.Select(i => i.FilePath).ToList();
                var results = await _detectionService.BatchDetect(paths, method);

                var allDefects = new List<DetectedDefect>();
                for (int i = 0; i < ImageList.Count; i++)
                {
                    var image = ImageList[i];
                    var result = results[i];

                    image.CachedDetections = result.Defects.ToList();
                    image.Annotations = result.Defects.Select(d => new DefectAnnotation
                    {
                        DefectType = d.DefectType,
                        Points = d.BoundingBox.Select(p => new Core.Models.Point(p.X, p.Y)).ToList(),
                        Color = d.Color
                    }).ToList();
                    image.HasDefects = result.Defects.Any();

                    allDefects.AddRange(result.Defects);
                    await PersistDetectionOutputsAsync(image, result.Defects);
                    Progress = (i + 1) * 100.0 / ImageList.Count;
                }

                DetectionResults = allDefects;
                OnPropertyChanged(nameof(SelectedOverlayDefects));
                TotalDefects = $"检测缺陷数: {allDefects.Count}";
                StatusMessage = $"检测完成（全部）。XML/Viz: {_detectionExportRoot}";
                ApplyEvaluationSummaryFromCache(ImageList);
            }

            IsDetecting = false;
            Progress = 100;
        }

        private void StopDetection()
        {
            IsDetecting = false;
            StatusMessage = "检测已停止";
        }

        private async void BatchDetection()
        {
            if (!ImageList.Any())
            {
                _dialogService.ShowWarning("警告", "请先添加图像");
                return;
            }

            IsDetecting = true;
            ResetDetectionExportSession();
            StatusMessage = $"批量检测 … 输出: {_detectionExportRoot}";
            Progress = 0;

            var paths = ImageList.Select(i => i.FilePath).ToList();
            var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);
            var results = await _detectionService.BatchDetect(paths, method);

            var allDefects = new List<DetectedDefect>();
            for (var i = 0; i < ImageList.Count && i < results.Count; i++)
            {
                var img = ImageList[i];
                var r = results[i];
                img.CachedDetections = r.Defects.ToList();
                img.Annotations = r.Defects.Select(d => new DefectAnnotation
                {
                    DefectType = d.DefectType,
                    Points = d.BoundingBox.Select(p => new Core.Models.Point(p.X, p.Y)).ToList(),
                    Color = d.Color
                }).ToList();
                img.HasDefects = r.Defects.Any();
                allDefects.AddRange(r.Defects);
                await PersistDetectionOutputsAsync(img, r.Defects);
                Progress = (i + 1) * 100.0 / results.Count;
            }

            DetectionResults = allDefects;
            OnPropertyChanged(nameof(SelectedOverlayDefects));
            IsDetecting = false;
            Progress = 100;

            TotalDefects = $"检测缺陷数: {allDefects.Count}";
            StatusMessage = $"批量检测完成。XML/Viz: {_detectionExportRoot}";
            ApplyEvaluationSummaryFromCache(ImageList);
        }

        private async void ExportVisualizations()
        {
            if (!ImageList.Any())
            {
                _dialogService.ShowWarning("警告", "请先添加并完成检测（或先批量检测）");
                return;
            }

            var folder = _dialogService.ShowOpenFolderDialog("选择导出标注可视化图的文件夹");
            if (string.IsNullOrEmpty(folder))
                return;

            var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);
            var manifest = Path.Combine(folder, "detection_viz_manifest.txt");
            var lines = new List<string>();
            var n = 0;
            foreach (var img in ImageList)
            {
                var defects = img.CachedDetections;
                if (defects == null || defects.Count == 0)
                {
                    var result = await _detectionService.Detect(img.FilePath, method);
                    defects = result.Defects;
                    img.CachedDetections = result.Defects.ToList();
                }

                var stem = Path.GetFileNameWithoutExtension(img.FilePath);
                var ext = Path.GetExtension(img.FilePath);
                var outPath = Path.Combine(folder, $"{stem}_viz{ext}");
                await _detectionService.SaveDetectionVisualizationAsync(img.FilePath, defects, outPath);
                lines.Add($"{img.FilePath}\t{outPath}\t{defects.Count}");
                n++;
            }

            await File.WriteAllLinesAsync(manifest, lines);
            OnPropertyChanged(nameof(SelectedOverlayDefects));
            _dialogService.ShowInfo("导出完成", $"已写入 {n} 张可视化图与清单 {manifest}");
        }

        private void UpdateStatistics(DetectionResult result)
        {
            TotalDefects = $"检测缺陷数: {result.Defects.Count}";
            ProcessingTime = $"处理时间: {result.ProcessingTime.TotalMilliseconds:F2}ms";
            AverageConfidence = $"平均置信度: {result.Confidence:P2}";

            if (result.Defects.Any())
            {
                var distribution = result.Defects
                    .GroupBy(d => d.DefectTypeName)
                    .Select(g => $"{g.Key}: {g.Count()}")
                    .ToList();
                DefectDistribution = "缺陷分布: " + string.Join(", ", distribution);
            }
            else
            {
                DefectDistribution = "缺陷分布: 无缺陷";
            }
        }

        private async void EvaluateAgainstVocGroundTruth()
        {
            if (!ImageList.Any())
            {
                _dialogService.ShowWarning("警告", "请先添加图像（建议从 VOC 的 JPEGImages 打开，以便找到上级 Annotations）");
                return;
            }

            IsDetecting = true;
            StatusMessage = "正在与 VOC 标注对比…";
            EvaluationSummary = "评估中…";

            var method = Enum.Parse<DetectionMethod>(SelectedDetectionMethod);
            var paths = ImageList.Select(i => i.FilePath).ToList();

            try
            {
                var summary = await _detectionService.EvaluateAgainstVocGroundTruthAsync(
                    paths,
                    method,
                    iouThreshold: (float)EvalIouThreshold,
                    minPredictionConfidence: (float)EvalMinConfidence);

                EvaluationSummary = summary.FormatLine();
                StatusMessage = summary.ImagesEvaluated == 0
                    ? "未找到可对比的 VOC XML（路径需在 JPEGImages 且上级有 Annotations）"
                    : "与标注对比完成";
                _dialogService.ShowInfo("与 VOC 标注对比", summary.FormatLine());
            }
            catch (Exception ex)
            {
                EvaluationSummary = $"评估失败: {ex.Message}";
                _dialogService.ShowWarning("评估失败", ex.Message);
            }
            finally
            {
                IsDetecting = false;
            }
        }
    }
}
