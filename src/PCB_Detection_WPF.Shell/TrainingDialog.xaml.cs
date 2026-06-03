using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Services;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace PCB_Detection_WPF.Shell
{
    public partial class TrainingDialog : Window
    {
        private TrainingService _trainingService;
        private string _datasetPath;
        private string _outputPath;

        public TrainingDialog(string datasetPath, string outputPath)
        {
            InitializeComponent();
            _trainingService = new TrainingService();
            _trainingService.TrainingProgressChanged += TrainingService_TrainingProgressChanged;
            _datasetPath = datasetPath;
            _outputPath = outputPath;

            DatasetPathTextBox.Text = datasetPath;
            OutputPathTextBox.Text = outputPath;
        }

        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            StartButton.IsEnabled = false;
            PauseTrainingButton.IsEnabled = true;
            CancelButton.Content = "取消";

            try
            {
                int epochs = int.TryParse(EpochsTextBox.Text, out int ep) ? ep : 50;
                float lr = float.TryParse(LearningRateTextBox.Text, out float l) ? l : 0.001f;
                int batch = int.TryParse(BatchSizeTextBox.Text, out int b) ? b : 16;
                float trainRatio = float.TryParse(TrainRatioTextBox.Text, out float tr) ? tr : 0.8f;
                trainRatio = Math.Clamp(trainRatio, 0.05f, 0.95f);
                int maxImg = int.TryParse(MaxImagesTextBox.Text, out int mi) ? mi : 0;
                if (maxImg < 0) maxImg = 0;
                int seed = int.TryParse(SplitSeedTextBox.Text, out int sd) ? sd : 42;
                string modelType = (ModelTypeComboBox.SelectedItem as ComboBoxItem)?.Content.ToString() ?? "yolov8n";

                bool resume = ResumeFromCheckpointCheckBox.IsChecked == true;
                if (resume)
                {
                    string lastPt = TrainingService.GetLastCheckpointPath(_outputPath, modelType);
                    if (!File.Exists(lastPt))
                    {
                        AppendLog($"未找到检查点: {lastPt}，将执行完整 VOC 转换与新训练。");
                        resume = false;
                        ResumeFromCheckpointCheckBox.IsChecked = false;
                    }
                }

                AppendLog("开始训练...");
                AppendLog($"数据集: {_datasetPath}");
                AppendLog($"输出路径: {_outputPath}");
                AppendLog($"模型类型: {modelType}");
                AppendLog(resume ? "模式: 从检查点继续" : "模式: 全新训练");
                AppendLog($"训练轮数: {epochs}");
                AppendLog($"学习率: {lr}");
                AppendLog($"批大小: {batch}");
                AppendLog($"train:val 比例: {trainRatio:P0} | 转换上限: {(maxImg == 0 ? "全部" : maxImg.ToString())} | 种子: {seed}");
                AppendLog($"优先 extended: {PreferExtendedCheckBox.IsChecked == true}");
                AppendLog("-------------------");

                var options = new TrainingOptions
                {
                    Epochs = epochs,
                    LearningRate = lr,
                    BatchSize = batch,
                    TrainRatio = trainRatio,
                    ModelType = modelType,
                    MaxImagesForConversion = maxImg,
                    PreferTrainvalExtended = PreferExtendedCheckBox.IsChecked == true,
                    SplitRandomSeed = seed,
                    ResumeFromLastCheckpoint = resume
                };

                var result = await _trainingService.Train(_datasetPath, _outputPath, options);

                if (result.WasPausedByUser)
                {
                    AppendLog("-------------------");
                    AppendLog("已暂停。请勾选「从检查点继续」并保持输出路径与模型类型一致后，再次点击「开始训练」。");
                    ResumeFromCheckpointCheckBox.IsChecked = true;
                    StartButton.IsEnabled = true;
                    CancelButton.Content = "关闭";
                    return;
                }

                if (string.IsNullOrEmpty(result.ModelPath) || !File.Exists(result.ModelPath))
                {
                    AppendLog("-------------------");
                    AppendLog("训练未正常结束（可能已取消、失败或未生成权重）。请查看上文日志。");
                    StartButton.IsEnabled = true;
                    CancelButton.Content = "确定";
                    ResumeFromCheckpointCheckBox.IsChecked = false;
                    return;
                }

                AppendLog("-------------------");
                AppendLog("训练完成!");
                AppendLog($"模型名称: {result.ModelName}");
                AppendLog($"模型路径: {result.ModelPath}");
                AppendLog($"mAP50: {result.Accuracy:F4} | mAP50-95: {result.Map50_95:F4} | P: {result.Precision:F4} | R: {result.Recall:F4} | F1: {result.F1Score:F4}");

                ResumeFromCheckpointCheckBox.IsChecked = false;
                CancelButton.Content = "确定";
            }
            catch (Exception ex)
            {
                AppendLog($"训练失败: {ex.Message}");
                CancelButton.Content = "确定";
                StartButton.IsEnabled = true;
                ResumeFromCheckpointCheckBox.IsChecked = false;
            }
            finally
            {
                PauseTrainingButton.IsEnabled = false;
                CancelButton.IsEnabled = true;
            }
        }

        private void PauseTrainingButton_Click(object sender, RoutedEventArgs e)
        {
            _trainingService.PauseTraining();
            AppendLog("已请求暂停（将结束 Python 进程；通常每个 epoch 会写入 last.pt）。");
        }

        private void TrainingService_TrainingProgressChanged(object? sender, TrainingProgressEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                if (e.Progress >= 0)
                {
                    ProgressBar.Value = e.Progress;
                }
                AppendLog(e.Message);
                if (e.Map50 > 0 || e.Map50_95 > 0 || e.Precision > 0 || e.Recall > 0)
                    AppendLog($"[指标] mAP50={e.Map50:F4} mAP50-95={e.Map50_95:F4} P={e.Precision:F4} R={e.Recall:F4} Loss={e.Loss:F4}");
            });
        }

        private void AppendLog(string message)
        {
            LogTextBox.AppendText($"{DateTime.Now:HH:mm:ss} - {message}\n");
            LogTextBox.ScrollToEnd();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            if (_trainingService.IsTraining())
            {
                _trainingService.CancelTraining();
                ResumeFromCheckpointCheckBox.IsChecked = false;
                CancelButton.IsEnabled = false;
                AppendLog("正在取消训练...");
            }
            else
            {
                Close();
            }
        }
    }
}
