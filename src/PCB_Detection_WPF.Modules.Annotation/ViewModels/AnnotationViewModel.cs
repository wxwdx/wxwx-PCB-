
using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Mvvm;
using PCB_Detection_WPF.Core.Models;
using System.Collections.Generic;
using System.Linq;

namespace PCB_Detection_WPF.Modules.Annotation.ViewModels
{
    public class AnnotationViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogService;
        private readonly IAnnotationService _annotationService;

        private List<ImageData> _imageList = new List<ImageData>();
        private ImageData _selectedImage;
        private List<DefectAnnotation> _annotations = new List<DefectAnnotation>();
        private List<string> _defectTypes = new List<string>();
        private string _selectedDefectType;
        private AnnotationMode _annotationMode = AnnotationMode.DrawRectangle;
        private string _statusMessage = "就绪";
        private string _annotationCount = "标注数: 0";

        public List<ImageData> ImageList
        {
            get => _imageList;
            set => SetProperty(ref _imageList, value);
        }

        public ImageData SelectedImage
        {
            get => _selectedImage;
            set
            {
                SetProperty(ref _selectedImage, value);
                if (value != null)
                {
                    Annotations = value.Annotations;
                    UpdateAnnotationCount();
                }
            }
        }

        public List<DefectAnnotation> Annotations
        {
            get => _annotations;
            set => SetProperty(ref _annotations, value);
        }

        public List<string> DefectTypes
        {
            get => _defectTypes;
            set => SetProperty(ref _defectTypes, value);
        }

        public string SelectedDefectType
        {
            get => _selectedDefectType;
            set => SetProperty(ref _selectedDefectType, value);
        }

        public AnnotationMode AnnotationMode
        {
            get => _annotationMode;
            set => SetProperty(ref _annotationMode, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public string AnnotationCount
        {
            get => _annotationCount;
            set => SetProperty(ref _annotationCount, value);
        }

        public DelegateCommand OpenImageCommand { get; }
        public DelegateCommand SaveAnnotationCommand { get; }
        public DelegateCommand SetRectangleModeCommand { get; }
        public DelegateCommand SetPolygonModeCommand { get; }
        public DelegateCommand SetSelectModeCommand { get; }
        public DelegateCommand DeleteAnnotationCommand { get; }
        public DelegateCommand PreviousImageCommand { get; }
        public DelegateCommand NextImageCommand { get; }

        public AnnotationViewModel(IDialogService dialogService, IAnnotationService annotationService)
        {
            _dialogService = dialogService;
            _annotationService = annotationService;

            OpenImageCommand = new DelegateCommand(OpenImage);
            SaveAnnotationCommand = new DelegateCommand(SaveAnnotation);
            SetRectangleModeCommand = new DelegateCommand(SetRectangleMode);
            SetPolygonModeCommand = new DelegateCommand(SetPolygonMode);
            SetSelectModeCommand = new DelegateCommand(SetSelectMode);
            DeleteAnnotationCommand = new DelegateCommand(DeleteAnnotation);
            PreviousImageCommand = new DelegateCommand(PreviousImage);
            NextImageCommand = new DelegateCommand(NextImage);

            LoadDefectTypes();
        }

        private void LoadDefectTypes()
        {
            DefectTypes = Enum.GetValues(typeof(DefectType))
                .Cast<DefectType>()
                .Select(t => t.ToString())
                .ToList();
        }

        private void OpenImage()
        {
            var path = _dialogService.ShowOpenFolderDialog("选择图像文件夹");
            if (!string.IsNullOrEmpty(path))
            {
                ImageList = _annotationService.LoadImagesFromDirectory(path);
                if (ImageList.Any())
                {
                    SelectedImage = ImageList.First();
                }
                StatusMessage = $"已加载 {ImageList.Count} 张图像";
            }
        }

        private void SaveAnnotation()
        {
            if (SelectedImage != null)
            {
                var xmlPath = System.IO.Path.ChangeExtension(SelectedImage.FilePath, ".xml");
                _annotationService.SaveAnnotations(xmlPath, Annotations);
                _dialogService.ShowInfo("保存成功", "标注已保存");
            }
        }

        private void SetRectangleMode()
        {
            AnnotationMode = AnnotationMode.DrawRectangle;
            StatusMessage = "当前模式: 矩形标注";
        }

        private void SetPolygonMode()
        {
            AnnotationMode = AnnotationMode.DrawPolygon;
            StatusMessage = "当前模式: 多边形标注";
        }

        private void SetSelectMode()
        {
            AnnotationMode = AnnotationMode.Select;
            StatusMessage = "当前模式: 选择";
        }

        private void DeleteAnnotation()
        {
            if (Annotations.Any())
            {
                Annotations.RemoveAt(Annotations.Count - 1);
                UpdateAnnotationCount();
            }
        }

        private void PreviousImage()
        {
            if (ImageList.Any() && SelectedImage != null)
            {
                var index = ImageList.IndexOf(SelectedImage);
                SelectedImage = ImageList[Math.Max(0, index - 1)];
            }
        }

        private void NextImage()
        {
            if (ImageList.Any() && SelectedImage != null)
            {
                var index = ImageList.IndexOf(SelectedImage);
                SelectedImage = ImageList[Math.Min(ImageList.Count - 1, index + 1)];
            }
        }

        private void UpdateAnnotationCount()
        {
            AnnotationCount = $"标注数: {Annotations.Count}";
        }
    }
}
