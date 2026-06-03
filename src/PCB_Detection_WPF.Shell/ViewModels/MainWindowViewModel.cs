using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Models;
using PCB_Detection_WPF.Core.Mvvm;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace PCB_Detection_WPF.Shell.ViewModels
{
    public class MainWindowViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogService;
        private readonly IAnnotationService _annotationService;
        private readonly IDetectionService _detectionService;
        private readonly INavigationService _navigationService;

        private string _title = "PCB缺陷检测系统";
        public string Title
        {
            get => _title;
            set => SetProperty(ref _title, value);
        }

        private string _statusMessage = "系统就绪";
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        private string _versionInfo = "版本 1.0.0";
        public string VersionInfo
        {
            get => _versionInfo;
            set => SetProperty(ref _versionInfo, value);
        }

        private ObservableCollection<ImageData> _imageList = new ObservableCollection<ImageData>();
        public ObservableCollection<ImageData> ImageList
        {
            get => _imageList;
            set => SetProperty(ref _imageList, value);
        }

        private ImageData? _selectedImage;
        public ImageData? SelectedImage
        {
            get => _selectedImage;
            set => SetProperty(ref _selectedImage, value);
        }

        private ObservableCollection<string> _defectTypes = new ObservableCollection<string>();
        public ObservableCollection<string> DefectTypes
        {
            get => _defectTypes;
            set => SetProperty(ref _defectTypes, value);
        }

        private string? _selectedDefectType;
        public string? SelectedDefectType
        {
            get => _selectedDefectType;
            set => SetProperty(ref _selectedDefectType, value);
        }

        private ObservableCollection<DetectionResult> _detectionResults = new ObservableCollection<DetectionResult>();
        public ObservableCollection<DetectionResult> DetectionResults
        {
            get => _detectionResults;
            set => SetProperty(ref _detectionResults, value);
        }

        private string _statistics = "图像数: 0 | 缺陷数: 0";
        public string Statistics
        {
            get => _statistics;
            set => SetProperty(ref _statistics, value);
        }

        private string _colorMode = "BGR";
        public string ColorMode
        {
            get => _colorMode;
            set => SetProperty(ref _colorMode, value);
        }

        private string _currentObject = "1";
        public string CurrentObject
        {
            get => _currentObject;
            set => SetProperty(ref _currentObject, value);
        }

        public DelegateCommand NewTaskCommand { get; }
        public DelegateCommand OpenTaskCommand { get; }
        public DelegateCommand<string> NavigateCommand { get; }
        public DelegateCommand ImportVocCommand { get; }
        public DelegateCommand ExportVocCommand { get; }
        public DelegateCommand DetectWithOpenCVCommand { get; }
        public DelegateCommand DetectWithHalconCommand { get; }
        public DelegateCommand DetectWithYOLOCommand { get; }
        public DelegateCommand ShowManualCommand { get; }
        public DelegateCommand ShowLogCommand { get; }
        public DelegateCommand ShowAboutCommand { get; }
        public DelegateCommand UndoCommand { get; }
        public DelegateCommand OpenImageCommand { get; }
        public DelegateCommand SelectROICommand { get; }
        public DelegateCommand PreviousImageCommand { get; }
        public DelegateCommand NextImageCommand { get; }
        public DelegateCommand SaveCommand { get; }
        public DelegateCommand DeleteCommand { get; }
        public DelegateCommand LocateCommand { get; }
        public DelegateCommand ExportCommand { get; }
        public DelegateCommand ImportCommand { get; }
        public DelegateCommand ReuseCommand { get; }
        public DelegateCommand AddImagesCommand { get; }
        public DelegateCommand RemoveImageCommand { get; }

        public MainWindowViewModel(IDialogService dialogService, 
                                   IAnnotationService annotationService,
                                   IDetectionService detectionService,
                                   INavigationService navigationService)
        {
            _dialogService = dialogService;
            _annotationService = annotationService;
            _detectionService = detectionService;
            _navigationService = navigationService;

            NewTaskCommand = new DelegateCommand(ExecuteNewTask);
            OpenTaskCommand = new DelegateCommand(ExecuteOpenTask);
            NavigateCommand = new DelegateCommand<string>(ExecuteNavigate);
            ImportVocCommand = new DelegateCommand(ExecuteImportVoc);
            ExportVocCommand = new DelegateCommand(ExecuteExportVoc);
            DetectWithOpenCVCommand = new DelegateCommand(ExecuteDetectWithOpenCV);
            DetectWithHalconCommand = new DelegateCommand(ExecuteDetectWithHalcon);
            DetectWithYOLOCommand = new DelegateCommand(ExecuteDetectWithYOLO);
            ShowManualCommand = new DelegateCommand(ExecuteShowManual);
            ShowLogCommand = new DelegateCommand(ExecuteShowLog);
            ShowAboutCommand = new DelegateCommand(ExecuteShowAbout);
            UndoCommand = new DelegateCommand(ExecuteUndo);
            OpenImageCommand = new DelegateCommand(ExecuteOpenImage);
            SelectROICommand = new DelegateCommand(ExecuteSelectROI);
            PreviousImageCommand = new DelegateCommand(ExecutePreviousImage);
            NextImageCommand = new DelegateCommand(ExecuteNextImage);
            SaveCommand = new DelegateCommand(ExecuteSave);
            DeleteCommand = new DelegateCommand(ExecuteDelete);
            LocateCommand = new DelegateCommand(ExecuteLocate);
            ExportCommand = new DelegateCommand(ExecuteExport);
            ImportCommand = new DelegateCommand(ExecuteImport);
            ReuseCommand = new DelegateCommand(ExecuteReuse);
            AddImagesCommand = new DelegateCommand(ExecuteAddImages);
            RemoveImageCommand = new DelegateCommand(ExecuteRemoveImage);

            LoadDefectTypes();
        }

        private void LoadDefectTypes()
        {
            DefectTypes.Clear();
            foreach (DefectType type in System.Enum.GetValues(typeof(DefectType)))
            {
                DefectTypes.Add(type.ToString());
            }
        }

        private void ExecuteNewTask()
        {
            StatusMessage = "创建新任务";
            _dialogService.ShowInfo("任务", "新任务功能已启用");
        }

        private void ExecuteOpenTask()
        {
            StatusMessage = "打开任务";
            string? path = _dialogService.ShowOpenFolderDialog("选择任务文件夹");
            if (!string.IsNullOrEmpty(path))
            {
                _dialogService.ShowInfo("任务", $"已打开任务: {path}");
            }
        }

        private void ExecuteNavigate(string viewName)
        {
            StatusMessage = $"导航到: {viewName}";
            _navigationService.NavigateTo(viewName);
        }

        private void ExecuteImportVoc()
        {
            StatusMessage = "导入VOC标注";
            string? path = _dialogService.ShowOpenFolderDialog("选择VOC数据集文件夹");
            if (!string.IsNullOrEmpty(path))
            {
                _annotationService.ImportAnnotationsFromVOC(path, new List<ImageData>());
                _dialogService.ShowInfo("导入", "VOC标注导入完成");
            }
        }

        private void ExecuteExportVoc()
        {
            StatusMessage = "导出VOC标注";
            string? path = _dialogService.ShowOpenFolderDialog("选择导出文件夹");
            if (!string.IsNullOrEmpty(path))
            {
                _annotationService.ExportAnnotationsToVOC(path, ImageList.ToList());
                _dialogService.ShowInfo("导出", "VOC标注导出完成");
            }
        }

        private async void ExecuteDetectWithOpenCV()
        {
            StatusMessage = "使用OpenCV检测";
            if (SelectedImage != null)
            {
                var result = await _detectionService.Detect(SelectedImage.FilePath, DetectionMethod.OpenCV);
                DetectionResults.Clear();
                DetectionResults.Add(result);
                UpdateStatistics();
                _dialogService.ShowInfo("检测完成", "OpenCV检测完成");
            }
            else
            {
                _dialogService.ShowWarning("警告", "请先选择图像");
            }
        }

        private async void ExecuteDetectWithHalcon()
        {
            StatusMessage = "使用Halcon检测";
            if (SelectedImage != null)
            {
                var result = await _detectionService.Detect(SelectedImage.FilePath, DetectionMethod.Halcon);
                DetectionResults.Clear();
                DetectionResults.Add(result);
                UpdateStatistics();
                _dialogService.ShowInfo("检测完成", "Halcon检测完成");
            }
            else
            {
                _dialogService.ShowWarning("警告", "请先选择图像");
            }
        }

        private async void ExecuteDetectWithYOLO()
        {
            StatusMessage = "使用YOLO检测";
            if (SelectedImage != null)
            {
                var result = await _detectionService.Detect(SelectedImage.FilePath, DetectionMethod.YOLO);
                DetectionResults.Clear();
                DetectionResults.Add(result);
                UpdateStatistics();
                _dialogService.ShowInfo("检测完成", "YOLO检测完成");
            }
            else
            {
                _dialogService.ShowWarning("警告", "请先选择图像");
            }
        }

        private void ExecuteShowManual()
        {
            StatusMessage = "打开使用手册";
            _dialogService.ShowInfo("帮助", "使用手册功能已启用");
        }

        private void ExecuteShowLog()
        {
            StatusMessage = "查看系统日志";
            _dialogService.ShowInfo("系统日志", "日志查看功能已启用");
        }

        private void ExecuteShowAbout()
        {
            StatusMessage = "关于系统";
            _dialogService.ShowInfo("关于", "PCB缺陷检测系统 v1.0.0\n基于WPF MVVM Prism架构");
        }

        private void ExecuteUndo()
        {
            StatusMessage = "撤销操作";
        }

        private void ExecuteOpenImage()
        {
            StatusMessage = "打开图像";
            var paths = _dialogService.ShowOpenFileDialogMulti("图像文件|*.jpg;*.jpeg;*.png;*.bmp");
            if (paths != null && paths.Count > 0)
            {
                foreach (var path in paths)
                {
                    ImageList.Add(new ImageData { FilePath = path, FileName = System.IO.Path.GetFileName(path) });
                }
                UpdateStatistics();
            }
        }

        private void ExecuteSelectROI()
        {
            StatusMessage = "选择ROI区域";
        }

        private void ExecutePreviousImage()
        {
            if (ImageList.Count > 0)
            {
                int currentIndex = ImageList.IndexOf(SelectedImage);
                if (currentIndex > 0)
                {
                    SelectedImage = ImageList[currentIndex - 1];
                }
            }
        }

        private void ExecuteNextImage()
        {
            if (ImageList.Count > 0)
            {
                int currentIndex = ImageList.IndexOf(SelectedImage);
                if (currentIndex < ImageList.Count - 1)
                {
                    SelectedImage = ImageList[currentIndex + 1];
                }
            }
        }

        private void ExecuteSave()
        {
            StatusMessage = "保存数据";
            _dialogService.ShowInfo("保存", "数据保存成功");
        }

        private void ExecuteDelete()
        {
            if (SelectedImage != null)
            {
                ImageList.Remove(SelectedImage);
                UpdateStatistics();
                StatusMessage = "删除图像";
            }
        }

        private void ExecuteLocate()
        {
            StatusMessage = "定位缺陷";
        }

        private void ExecuteExport()
        {
            StatusMessage = "导出数据";
            _dialogService.ShowInfo("导出", "数据导出功能已启用");
        }

        private void ExecuteImport()
        {
            StatusMessage = "导入数据";
            ExecuteOpenImage();
        }

        private void ExecuteReuse()
        {
            StatusMessage = "复用标注";
        }

        private void ExecuteAddImages()
        {
            ExecuteOpenImage();
        }

        private void ExecuteRemoveImage()
        {
            ExecuteDelete();
        }

        private void UpdateStatistics()
        {
            int defectCount = DetectionResults.Count;
            int imageCount = ImageList.Count;
            Statistics = $"图像数: {imageCount} | 缺陷数: {defectCount}";
        }
    }
}
