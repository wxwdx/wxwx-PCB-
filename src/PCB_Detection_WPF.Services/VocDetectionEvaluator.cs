using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Services;

/// <summary>預測框與 VOC 標註對齊統計（類別需一致且 IoU≥閾值視為 TP）。</summary>
public static class VocDetectionEvaluator
{
    public static VocDetectionEvalSummary Aggregate(
        IReadOnlyList<(string ImagePath, IReadOnlyList<DetectedDefect> Predictions, IReadOnlyList<DetectedDefect> GroundTruth)> items,
        float iouThreshold,
        float minPredictionConfidence)
    {
        var summary = new VocDetectionEvalSummary();
        foreach (var (_, pred, gt) in items)
        {
            if (gt == null || gt.Count == 0)
                continue;

            summary.ImagesEvaluated++;
            CountMatches(gt, pred, iouThreshold, minPredictionConfidence, out var tp, out var fp, out var fn);
            summary.TruePositives += tp;
            summary.FalsePositives += fp;
            summary.FalseNegatives += fn;
        }

        var tpT = summary.TruePositives;
        var fpT = summary.FalsePositives;
        var fnT = summary.FalseNegatives;
        summary.Precision = tpT + fpT == 0 ? 0 : (double)tpT / (tpT + fpT);
        summary.Recall = tpT + fnT == 0 ? 0 : (double)tpT / (tpT + fnT);
        summary.F1 = summary.Precision + summary.Recall < 1e-9
            ? 0
            : 2 * summary.Precision * summary.Recall / (summary.Precision + summary.Recall);

        return summary;
    }

    private static void CountMatches(
        IReadOnlyList<DetectedDefect> groundTruth,
        IReadOnlyList<DetectedDefect>? predictions,
        float iouThreshold,
        float minPredictionConfidence,
        out int tp,
        out int fp,
        out int fn)
    {
        tp = 0;
        var preds = (predictions ?? Array.Empty<DetectedDefect>())
            .Where(p => !p.IsGroundTruth && p.Confidence >= minPredictionConfidence && p.BoundingBox?.Count >= 2)
            .ToList();

        var gtList = groundTruth
            .Where(g => g.BoundingBox?.Count >= 2)
            .Select(g => new GtItem(
                CanonicalLabel(g.DefectTypeName),
                (float)g.BoundingBox![0].X,
                (float)g.BoundingBox[0].Y,
                (float)g.BoundingBox[1].X,
                (float)g.BoundingBox[1].Y))
            .Where(x => !string.IsNullOrEmpty(x.Label))
            .ToList();

        var gtUsed = new bool[gtList.Count];

        foreach (var p in preds)
        {
            var plab = CanonicalLabel(p.DefectTypeName);
            var (px1, py1, px2, py2) = Box(p);

            var bestJ = -1;
            var bestIou = 0f;
            for (var j = 0; j < gtList.Count; j++)
            {
                if (gtUsed[j])
                    continue;
                var g = gtList[j];
                if (!string.Equals(g.Label, plab, StringComparison.OrdinalIgnoreCase))
                    continue;
                var iou = IoU(px1, py1, px2, py2, g.X1, g.Y1, g.X2, g.Y2);
                if (iou > bestIou)
                {
                    bestIou = iou;
                    bestJ = j;
                }
            }

            if (bestJ >= 0 && bestIou >= iouThreshold)
            {
                gtUsed[bestJ] = true;
                tp++;
            }
        }

        fp = preds.Count - tp;
        fn = gtUsed.Count(u => !u);
    }

    private static string CanonicalLabel(string? name) =>
        PcbVocYoloDataset.NormalizeDatasetClassName(name ?? "");

    private static (float x1, float y1, float x2, float y2) Box(DetectedDefect d)
    {
        var b = d.BoundingBox!;
        return ((float)b[0].X, (float)b[0].Y, (float)b[1].X, (float)b[1].Y);
    }

    private static float IoU(float ax1, float ay1, float ax2, float ay2, float bx1, float by1, float bx2, float by2)
    {
        var ix1 = Math.Max(ax1, bx1);
        var iy1 = Math.Max(ay1, by1);
        var ix2 = Math.Min(ax2, bx2);
        var iy2 = Math.Min(ay2, by2);
        var inter = Math.Max(0, ix2 - ix1) * Math.Max(0, iy2 - iy1);
        var a = Math.Max(0, ax2 - ax1) * Math.Max(0, ay2 - ay1);
        var b = Math.Max(0, bx2 - bx1) * Math.Max(0, by2 - by1);
        return inter / (a + b - inter + 1e-6f);
    }

    private sealed record GtItem(string Label, float X1, float Y1, float X2, float Y2);
}
