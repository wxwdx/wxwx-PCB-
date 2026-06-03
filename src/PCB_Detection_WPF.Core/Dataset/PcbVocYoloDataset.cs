using PCB_Detection_WPF.Core.Enums;

namespace PCB_Detection_WPF.Core.Dataset
{
    /// <summary>
    /// DeepPCB / VOC 風格資料集路徑解析，以及與 YOLO 類別索引一致的 PCB 缺陷名稱（須與 data.yaml 順序一致）。
    /// </summary>
    public static class PcbVocYoloDataset
    {
        /// <summary>與訓練用 data.yaml 中 names 0..nc-1 順序一致。</summary>
        public static readonly string[] DefaultClassNames =
        {
            "MissingHole", "MouseBite", "OpenCircuit", "Short", "Spur", "CopperExposure",
            "SolderBall", "MissingComponent", "Misalignment", "Tombstone", "Bridging",
            "PinHole", "Cracks", "Delamination", "Warping", "Oxidation", "Scratches", "Contamination"
        };

        /// <summary>
        /// 若使用者選的是 VOCdevkit 根目錄，實際標註常在 VOC2007 子目錄下。
        /// </summary>
        public static string ResolveVocRoot(string? userPath)
        {
            if (string.IsNullOrWhiteSpace(userPath))
                return userPath ?? string.Empty;

            var p = Path.GetFullPath(userPath.Trim());
            if (IsVocLayout(p))
                return p;

            foreach (var sub in new[] { "VOC2007", "VOC2012", "VOC2007_train", "VOC2007_test" })
            {
                var nested = Path.Combine(p, sub);
                if (IsVocLayout(nested))
                    return nested;
            }

            // 常見配置：…/VOC2007/JPEGImages — 選到 JPEGImages 時上層即 VOC 根
            try
            {
                var di = new DirectoryInfo(p);
                if (di.Name.Equals("JPEGImages", StringComparison.OrdinalIgnoreCase))
                {
                    var parent = di.Parent?.FullName;
                    if (!string.IsNullOrEmpty(parent) && IsVocLayout(parent))
                        return parent;
                }
            }
            catch
            {
                // ignore
            }

            return p;
        }

        public static bool IsVocLayout(string root)
        {
            return Directory.Exists(Path.Combine(root, "Annotations"))
                   && Directory.Exists(Path.Combine(root, "JPEGImages"));
        }

        /// <summary>將資料集常見寫法（蛇形、小寫）對應到 DefaultClassNames 中的規範名。</summary>
        public static string NormalizeDatasetClassName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            var key = raw.Trim();

            for (var i = 0; i < DefaultClassNames.Length; i++)
            {
                if (key.Equals(DefaultClassNames[i], StringComparison.OrdinalIgnoreCase))
                    return DefaultClassNames[i];
            }

            if (CanonicalAliases.TryGetValue(key.Replace(" ", "", StringComparison.Ordinal), out var canonical))
                return canonical;

            var snake = key.Replace("-", "_", StringComparison.Ordinal);
            if (CanonicalAliases.TryGetValue(snake, out canonical))
                return canonical;

            return key;
        }

        /// <summary>VOC / DeepPCB 等資料集常用別名 → data.yaml 規範類別名。</summary>
        private static readonly Dictionary<string, string> CanonicalAliases =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["missing_hole"] = "MissingHole",
                ["mouse_bite"] = "MouseBite",
                ["open_circuit"] = "OpenCircuit",
                ["short"] = "Short",
                ["spur"] = "Spur",
                ["copper_exposure"] = "CopperExposure",
                ["solder_ball"] = "SolderBall",
                ["missing_component"] = "MissingComponent",
                ["componentmissing"] = "MissingComponent",
                ["misalignment"] = "Misalignment",
                ["componentmisalignment"] = "Misalignment",
                ["tombstone"] = "Tombstone",
                ["bridging"] = "Bridging",
                ["solderbridge"] = "Bridging",
                ["pin_hole"] = "PinHole",
                ["cracks"] = "Cracks",
                ["delamination"] = "Delamination",
                ["warping"] = "Warping",
                ["warpage"] = "Warping",
                ["crack"] = "Cracks",
                ["oxidation"] = "Oxidation",
                ["scratches"] = "Scratches",
                ["contamination"] = "Contamination",
            };

        public static int GetYoloClassId(string className)
        {
            if (string.IsNullOrWhiteSpace(className))
                return -1;

            var canonical = NormalizeDatasetClassName(className);
            for (var i = 0; i < DefaultClassNames.Length; i++)
            {
                if (canonical.Equals(DefaultClassNames[i], StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        /// <summary>將資料集 / 模型輸出的類別字串對應到 UI 列舉（名稱與列舉不完全相同時在此轉換）。</summary>
        public static DefectType MapClassNameToDefectType(string? className)
        {
            if (string.IsNullOrWhiteSpace(className))
                return DefectType.MissingHole;

            var n = NormalizeDatasetClassName(className.Trim());
            return n switch
            {
                "MissingHole" => DefectType.MissingHole,
                "MouseBite" => DefectType.MouseBite,
                "OpenCircuit" => DefectType.OpenCircuit,
                "Short" => DefectType.Short,
                "Spur" => DefectType.Spur,
                "CopperExposure" => DefectType.CopperExposure,
                "SolderBall" => DefectType.SolderBall,
                "MissingComponent" => DefectType.ComponentMissing,
                "Misalignment" => DefectType.ComponentMisalignment,
                "Tombstone" => DefectType.Tombstone,
                "Bridging" => DefectType.SolderBridge,
                "PinHole" => DefectType.Crack,
                "Cracks" => DefectType.Crack,
                "Delamination" => DefectType.Delamination,
                "Warping" => DefectType.Warpage,
                "Oxidation" => DefectType.Contamination,
                "Scratches" => DefectType.Contamination,
                "Contamination" => DefectType.Contamination,
                _ => Enum.TryParse<DefectType>(n, true, out var e) ? e : DefectType.MissingHole
            };
        }
    }
}
