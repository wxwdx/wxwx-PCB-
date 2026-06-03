
using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface IDetectionService
    {
        Task<DetectionResult> Detect(string imagePath, DetectionMethod method);
        Task<List<DetectionResult>> BatchDetect(List<string> imagePaths, DetectionMethod method);
        void LoadModel(string modelPath, DetectionMethod method);
        bool IsModelLoaded(DetectionMethod method);
        List<DefectType> GetSupportedDefectTypes(DetectionMethod method);

        /// <summary>僅作用於 YOLO ONNX 推理。</summary>
        void SetYoloInferenceThresholds(float confidence, float nms);

        /// <summary>
        /// Halcon 參考圖差分前，是否用相位相關估計平移並對參考灰度圖做 Affine 對齊（緩解相機微動）。
        /// DEEP_ALL 同類流程多在封裝 DLL 的 ImageComparatorTools + Ref/ref_mask 中完成；此處為輕量替代。
        /// </summary>
        void SetHalconReferenceTranslationAlign(bool enabled);

        /// <summary>將檢測框繪製後存成影像（例如 *_viz.jpg）。</summary>
        Task SaveDetectionVisualizationAsync(string imagePath, IReadOnlyList<DetectedDefect> defects, string outputImagePath);

        /// <summary>將預測結果寫成 Pascal VOC XML（不含 IsGroundTruth 項）。</summary>
        Task SaveDetectionVocXmlAsync(string imagePath, IReadOnlyList<DetectedDefect> defects, string outputXmlPath, CancellationToken cancellationToken = default);

        /// <summary>對影像路徑列表逐張檢測，並與 VOC Annotations（FindGroundTruthXml）對比，彙總 P/R/F1。</summary>
        Task<VocDetectionEvalSummary> EvaluateAgainstVocGroundTruthAsync(
            IReadOnlyList<string> imagePaths,
            DetectionMethod method,
            float iouThreshold,
            float minPredictionConfidence,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// 使用已得到的檢測結果與 VOC 人工標註對比（不再次推理）。僅統計存在 XML 且至少一個標註框的圖像。
        /// </summary>
        VocDetectionEvalSummary EvaluateCachedAgainstVocGroundTruth(
            IReadOnlyList<(string ImagePath, IReadOnlyList<DetectedDefect>? Predictions)> items,
            float iouThreshold,
            float minPredictionConfidence);
    }
}
