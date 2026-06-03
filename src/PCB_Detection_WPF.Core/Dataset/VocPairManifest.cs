namespace PCB_Detection_WPF.Core.Dataset
{
    /// <summary>
    /// 可選：在 VOC 根目錄放置 yolo_pairs.csv，強制「缺陷圖 stem ↔ 好圖 stem」成對訓練，避免標註與影像錯配。
    /// 格式（UTF-8，第一列標題可省略）：defect_stem,good_stem
    /// good_stem 可留空表示僅使用缺陷圖（仍須對應同名 xml）。
    /// </summary>
    public sealed record VocPairRow(string DefectStem, string? GoodStem);

    public static class VocPairManifest
    {
        public const string FileName = "yolo_pairs.csv";

        public static bool TryLoad(string vocRoot, out List<VocPairRow> rows, out string? error)
        {
            rows = new List<VocPairRow>();
            error = null;
            var path = Path.Combine(vocRoot, FileName);
            if (!File.Exists(path))
                return false;

            try
            {
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
                        continue;
                    var parts = line.Split(',', StringSplitOptions.None);
                    if (parts.Length < 1)
                        continue;
                    var defect = parts[0].Trim();
                    if (string.IsNullOrEmpty(defect))
                        continue;
                    string? good = parts.Length >= 2 ? parts[1].Trim() : null;
                    if (string.IsNullOrEmpty(good))
                        good = null;
                    if (defect.Equals("defect_stem", StringComparison.OrdinalIgnoreCase))
                        continue;
                    rows.Add(new VocPairRow(defect, good));
                }

                if (rows.Count == 0)
                {
                    error = $"{FileName} 無有效資料列";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
