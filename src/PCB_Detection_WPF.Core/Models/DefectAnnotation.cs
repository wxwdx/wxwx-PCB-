
using PCB_Detection_WPF.Core.Enums;
using System.Collections.Generic;

namespace PCB_Detection_WPF.Core.Models
{
    public class DefectAnnotation
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public DefectType DefectType { get; set; }
        public List<Point> Points { get; set; } = new List<Point>();
        public bool IsSelected { get; set; } = false;
        public string Color { get; set; } = "#FF0000";
    }

    public class Point
    {
        public double X { get; set; }
        public double Y { get; set; }

        public Point() { }

        public Point(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    public class ImageData
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string OriginalPath { get; set; }
        public List<DefectAnnotation> Annotations { get; set; } = new List<DefectAnnotation>();
        /// <summary>最近一次檢測結果，供畫面疊框（切換列表項時與目前影像一致）。</summary>
        public List<DetectedDefect>? CachedDetections { get; set; }

        /// <summary>從 VOC Annotations 載入的人工框（與 CachedDetections 分開繪製）。</summary>
        public List<DetectedDefect>? GroundTruthDetections { get; set; }
        public bool HasDefects { get; set; } = false;
        public string Status { get; set; } = "未标注";
        public long FileSize { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public class DetectionResult
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string ImagePath { get; set; }
        public List<DetectedDefect> Defects { get; set; } = new List<DetectedDefect>();
        public DetectionMethod Method { get; set; }
        public double Confidence { get; set; }
        public TimeSpan ProcessingTime { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
    }

    public class DetectedDefect
    {
        public DefectType DefectType { get; set; }
        public string DefectTypeName { get; set; }
        public List<Point> BoundingBox { get; set; } = new List<Point>();
        public double Confidence { get; set; }
        public string Color { get; set; }

        /// <summary>人工 VOC 標註；畫面上以虛線與預測區分。</summary>
        public bool IsGroundTruth { get; set; }
    }

    public class TrainingResult
    {
        public string ModelPath { get; set; }
        public string ModelName { get; set; }
        public int Epoch { get; set; }
        public double Loss { get; set; }
        /// <summary>驗證集 mAP@0.5（與 Ultralytics metrics/mAP50(B) 對齊）。</summary>
        public double Accuracy { get; set; }
        /// <summary>驗證集 mAP@0.5:0.95。</summary>
        public double Map50_95 { get; set; }
        public double Precision { get; set; }
        public double Recall { get; set; }
        public double F1Score { get; set; }
        public DateTime TrainingDate { get; set; } = DateTime.Now;
        public int TotalSamples { get; set; }
        public int TrainingSamples { get; set; }
        public int ValidationSamples { get; set; }

        /// <summary>用户点击「暂停训练」导致 Python 被中断；可再次开始并从 last.pt 继续。</summary>
        public bool WasPausedByUser { get; set; }
    }

    /// <summary>將當前列表中的預測框與 VOC XML 人工標註對比（IoU + 類別一致計 TP）。</summary>
    public class VocDetectionEvalSummary
    {
        public int ImagesEvaluated { get; set; }
        public int ImagesSkippedNoGroundTruth { get; set; }
        public int TruePositives { get; set; }
        public int FalsePositives { get; set; }
        public int FalseNegatives { get; set; }
        public double Precision { get; set; }
        public double Recall { get; set; }
        public double F1 { get; set; }

        public string FormatLine() =>
            $"有标注: {ImagesEvaluated} | 无标注跳过: {ImagesSkippedNoGroundTruth} | TP={TruePositives} FP={FalsePositives} FN={FalseNegatives} | P={Precision:P2} R={Recall:P2} F1={F1:P2}";
    }

    public class TaskInfo
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; }
        public string Description { get; set; }
        public Enums.TaskStatus Status { get; set; } = Enums.TaskStatus.Created;
        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime ModifiedDate { get; set; } = DateTime.Now;
        public string DatasetPath { get; set; }
        public string ModelPath { get; set; }
        public List<string> ImagePaths { get; set; } = new List<string>();
        public List<DefectType> DefectTypes { get; set; } = new List<DefectType>();
        public int TotalImages { get; set; }
        public int AnnotatedImages { get; set; }
        public string LastModelUsed { get; set; }
    }
}
