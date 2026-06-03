using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Mvvm;
using PCB_Detection_WPF.Core.Paths;
using System.Collections.Generic;
using System.IO;

namespace PCB_Detection_WPF.Modules.Training.ViewModels
{
    public class TrainingViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogService;
        private readonly ITrainingService _trainingService;

        private List<string> _modelTypes = new List<string> { "YOLOv8", "YOLOv11", "Faster R-CNN", "SSD" };
        private string _selectedModelType = "YOLOv8";
        private string _epochs = "100";
        private string _learningRate = "0.001";
        private string _batchSize = "32";
        private string _trainRatio = "0.8";
        private string _maxImagesForConversion = "0";
        private bool _preferTrainvalExtended = true;
        private string _splitRandomSeed = "42";
        private bool _useAugmentation = true;
        private string _datasetPath = "";
        private string _outputPath = "";
        private string _datasetInfo = "数据集: 未选择";
        private string _trainingLog = "";
        private double _progress = 0;
        private bool _isTraining = false;
        private string _statusMessage = "就绪";
        private string _trainingStats = "";

        public List<string> ModelTypes
        {
            get => _modelTypes;
            set => SetProperty(ref _modelTypes, value);
        }

        public string SelectedModelType
        {
            get => _selectedModelType;
            set => SetProperty(ref _selectedModelType, value);
        }

        public string Epochs
        {
            get => _epochs;
            set => SetProperty(ref _epochs, value);
        }

        public string LearningRate
        {
            get => _learningRate;
            set => SetProperty(ref _learningRate, value);
        }

        public string BatchSize
        {
            get => _batchSize;
            set => SetProperty(ref _batchSize, value);
        }

        public string TrainRatio
        {
            get => _trainRatio;
            set => SetProperty(ref _trainRatio, value);
        }

        /// <summary>0=全部；否则 VOC→YOLO 随机子集（无 pair_manifest 时）。</summary>
        public string MaxImagesForConversion
        {
            get => _maxImagesForConversion;
            set => SetProperty(ref _maxImagesForConversion, value);
        }

        public bool PreferTrainvalExtended
        {
            get => _preferTrainvalExtended;
            set => SetProperty(ref _preferTrainvalExtended, value);
        }

        public string SplitRandomSeed
        {
            get => _splitRandomSeed;
            set => SetProperty(ref _splitRandomSeed, value);
        }

        public bool UseAugmentation
        {
            get => _useAugmentation;
            set => SetProperty(ref _useAugmentation, value);
        }

        public string DatasetPath
        {
            get => _datasetPath;
            set => SetProperty(ref _datasetPath, value);
        }

        public string OutputPath
        {
            get => _outputPath;
            set => SetProperty(ref _outputPath, value);
        }

        public string DatasetInfo
        {
            get => _datasetInfo;
            set => SetProperty(ref _datasetInfo, value);
        }

        public string TrainingLog
        {
            get => _trainingLog;
            set => SetProperty(ref _trainingLog, value);
        }

        public double Progress
        {
            get => _progress;
            set => SetProperty(ref _progress, value);
        }

        public bool IsTraining
        {
            get => _isTraining;
            set => SetProperty(ref _isTraining, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public string TrainingStats
        {
            get => _trainingStats;
            set => SetProperty(ref _trainingStats, value);
        }

        public DelegateCommand SelectDatasetCommand { get; }
        public DelegateCommand SelectOutputCommand { get; }
        public DelegateCommand StartTrainingCommand { get; }
        public DelegateCommand StopTrainingCommand { get; }

        public TrainingViewModel(IDialogService dialogService, ITrainingService trainingService)
        {
            _dialogService = dialogService;
            _trainingService = trainingService;

            SelectDatasetCommand = new DelegateCommand(SelectDataset);
            SelectOutputCommand = new DelegateCommand(SelectOutput);
            StartTrainingCommand = new DelegateCommand(StartTraining);
            StopTrainingCommand = new DelegateCommand(StopTraining);

            _trainingService.TrainingProgressChanged += OnTrainingProgressChanged;

            Directory.CreateDirectory(AppArtifactPaths.RunsDirectory);
            OutputPath = AppArtifactPaths.RunsDirectory;
        }

        private void SelectDataset()
        {
            var path = _dialogService.ShowOpenFolderDialog("选择数据集文件夹");
            if (!string.IsNullOrEmpty(path))
            {
                var vocRoot = PcbVocYoloDataset.ResolveVocRoot(path);
                DatasetPath = vocRoot;

                string jpegImagesPath = Path.Combine(vocRoot, "JPEGImages");
                string annotationsPath = Path.Combine(vocRoot, "Annotations");
                string imageSetsPath = Path.Combine(vocRoot, "ImageSets", "Main");

                int imageCount = 0;
                int annotationCount = 0;
                int trainvalCount = 0;
                int testCount = 0;

                if (Directory.Exists(jpegImagesPath))
                {
                    imageCount = Directory.GetFiles(jpegImagesPath, "*.jpg").Length + 
                                 Directory.GetFiles(jpegImagesPath, "*.png").Length;
                }
                else
                {
                    imageCount = Directory.GetFiles(vocRoot, "*.jpg").Length +
                                 Directory.GetFiles(vocRoot, "*.png").Length;
                }

                if (Directory.Exists(annotationsPath))
                {
                    annotationCount = Directory.GetFiles(annotationsPath, "*.xml").Length;
                }

                if (File.Exists(Path.Combine(imageSetsPath, "trainval.txt")))
                {
                    trainvalCount = File.ReadAllLines(Path.Combine(imageSetsPath, "trainval.txt")).Length;
                }

                var extTv = Path.Combine(imageSetsPath, "trainval_extended.txt");
                var extNote = File.Exists(extTv)
                    ? $"\ntrainval_extended.txt: {File.ReadAllLines(extTv).Length} 行（勾选「优先 extended」时用于 train/val 划分）"
                    : "\n（可选）生成 trainval_extended.txt 可将未列入 trainval 的图纳入同一划分规则";

                if (File.Exists(Path.Combine(imageSetsPath, "test.txt")))
                {
                    testCount = File.ReadAllLines(Path.Combine(imageSetsPath, "test.txt")).Length;
                }

                var pairManifest = Path.Combine(vocRoot, VocPairManifest.FileName);
                var pairNote = File.Exists(pairManifest)
                    ? $"\n已检测到 {VocPairManifest.FileName}：将仅按清单成对导出缺陷图+好图。"
                    : $"\n（可选）在 VOC 根目录放置 {VocPairManifest.FileName} 可强制 defect_stem,good_stem 成对。";

                if (Directory.Exists(jpegImagesPath) && Directory.Exists(annotationsPath))
                {
                    DatasetInfo = $"VOC数据集: {vocRoot}\n图像: {imageCount} | 标注: {annotationCount}\n训练+验证(trainval.txt): {trainvalCount} | 测试: {testCount}{extNote}{pairNote}";
                }
                else
                {
                    DatasetInfo = $"数据集: {vocRoot}\n图像: {imageCount} | 标注: {annotationCount}\n（若選的是 VOCdevkit，請確認內含 VOC2007 子資料夾）{extNote}{pairNote}";
                }
            }
        }

        private void SelectOutput()
        {
            var path = _dialogService.ShowOpenFolderDialog("选择输出文件夹", OutputPath);
            if (!string.IsNullOrEmpty(path))
            {
                OutputPath = path;
            }
        }

        private async void StartTraining()
        {
            if (string.IsNullOrEmpty(DatasetPath))
            {
                _dialogService.ShowWarning("警告", "请先选择数据集");
                return;
            }

            if (string.IsNullOrEmpty(OutputPath))
            {
                _dialogService.ShowWarning("警告", "请先选择输出路径");
                return;
            }

            IsTraining = true;
            StatusMessage = "训练中...";
            TrainingLog = "开始训练...\n";

            int maxConv = 0;
            int.TryParse(MaxImagesForConversion?.Trim(), out maxConv);
            if (maxConv < 0) maxConv = 0;

            int seed = 42;
            int.TryParse(SplitRandomSeed?.Trim(), out seed);

            var options = new TrainingOptions
            {
                Epochs = int.Parse(Epochs),
                LearningRate = float.Parse(LearningRate),
                BatchSize = int.Parse(BatchSize),
                TrainRatio = float.Parse(TrainRatio),
                ModelType = SelectedModelType,
                UseAugmentation = UseAugmentation,
                MaxImagesForConversion = maxConv,
                PreferTrainvalExtended = PreferTrainvalExtended,
                SplitRandomSeed = seed
            };

            var parent = string.IsNullOrWhiteSpace(OutputPath)
                ? AppArtifactPaths.RunsDirectory
                : Path.GetFullPath(OutputPath.Trim());
            var runDir = Path.Combine(parent, "run_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(runDir);
            TrainingLog += $"本次训练输出目录: {runDir}\n";

            var result = await _trainingService.Train(DatasetPath, runDir, options);

            IsTraining = false;
            Progress = 100;

            if (result != null)
            {
                TrainingLog += $"训练完成！\n";
                TrainingLog += $"模型路径: {result.ModelPath}\n";
                TrainingLog += $"mAP50 (Accuracy): {result.Accuracy:F4}\n";
                TrainingLog += $"mAP50-95: {result.Map50_95:F4}\n";
                TrainingLog += $"精度(P): {result.Precision:F4}\n";
                TrainingLog += $"召回(R): {result.Recall:F4}\n";
                TrainingLog += $"F1分数: {result.F1Score:F4}\n";
                StatusMessage = "训练完成";
                _dialogService.ShowInfo("训练完成", "模型训练成功！");
            }
        }

        private void StopTraining()
        {
            _trainingService.CancelTraining();
            StatusMessage = "训练已停止";
        }

        private void OnTrainingProgressChanged(object sender, TrainingProgressEventArgs e)
        {
            Progress = e.Progress;
            TrainingLog += $"{e.Message}\n";
            TrainingStats =
                $"Epoch: {e.CurrentEpoch}/{e.TotalEpochs} | Loss: {e.Loss:F4} | " +
                $"mAP50: {e.Map50:F4} | mAP50-95: {e.Map50_95:F4} | P: {e.Precision:F4} | R: {e.Recall:F4}";
        }
    }
}
