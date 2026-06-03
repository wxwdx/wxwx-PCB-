
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface ITrainingService
    {
        Task<TrainingResult> Train(string datasetPath, string outputPath, TrainingOptions options);
        Task CancelTraining();
        /// <summary>中断当前 Ultralytics 训练进程（依赖已写入的 last.pt 稍后继续）。</summary>
        void PauseTraining();
        bool IsTraining();
        event EventHandler<TrainingProgressEventArgs> TrainingProgressChanged;
    }

    public class TrainingOptions
    {
        public int Epochs { get; set; } = 100;
        public float LearningRate { get; set; } = 0.001f;
        public int BatchSize { get; set; } = 32;
        /// <summary>对出现在 trainval（或 extended）名单内的样本，按 stem 哈希划入 train 的比例；test.txt 仍进 test。</summary>
        public float TrainRatio { get; set; } = 0.8f;
        public string ModelType { get; set; } = "YOLOv8";
        public bool UseAugmentation { get; set; } = true;
        public string Optimizer { get; set; } = "Adam";

        /// <summary>0 表示不限制；否则 VOC→YOLO 时随机抽取最多 N 张（无 pair_manifest 时）。</summary>
        public int MaxImagesForConversion { get; set; }

        /// <summary>若存在 ImageSets/Main/trainval_extended.txt 则优先用它划分 train/val（含独立命名的缺陷图）。</summary>
        public bool PreferTrainvalExtended { get; set; } = true;

        public int SplitRandomSeed { get; set; } = 42;

        /// <summary>为 true 时跳过 VOC→YOLO 重建（复用 outputPath/yolo_dataset），并让 Python 从 last.pt 以 resume=True 继续。</summary>
        public bool ResumeFromLastCheckpoint { get; set; }
    }

    public class TrainingProgressEventArgs : EventArgs
    {
        public int CurrentEpoch { get; set; }
        public int TotalEpochs { get; set; }
        public double Loss { get; set; }
        /// <summary>mAP@0.5（驗證行解析或 Python 回傳）。</summary>
        public double Accuracy { get; set; }
        public double Map50 { get; set; }
        public double Map50_95 { get; set; }
        public double Precision { get; set; }
        public double Recall { get; set; }
        public double Progress { get; set; }
        public string Message { get; set; }
    }
}
