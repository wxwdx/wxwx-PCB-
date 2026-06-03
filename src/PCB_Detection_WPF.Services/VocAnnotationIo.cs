using System.Globalization;
using System.IO;
using System.Xml.Linq;
using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Services;

public static class VocAnnotationIo
{
    /// <summary>依 VOC 慣例：與 JPEGImages 同層的 Annotations/{stem}.xml，或與影像同目錄的 {stem}.xml。</summary>
    public static string? FindGroundTruthXml(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return null;

        var stem = Path.GetFileNameWithoutExtension(imagePath);
        var dir = Path.GetDirectoryName(imagePath);
        if (string.IsNullOrEmpty(dir))
            return null;

        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(dir, "..", "Annotations", stem + ".xml")),
            Path.Combine(dir, stem + ".xml"),
        };

        foreach (var p in candidates)
        {
            if (File.Exists(p))
                return p;
        }

        return null;
    }

    public static IReadOnlyList<DetectedDefect> ReadGroundTruthDetections(string xmlPath)
    {
        var list = new List<DetectedDefect>();
        if (!File.Exists(xmlPath))
            return list;

        var doc = XDocument.Load(xmlPath);
        var size = doc.Descendants("size").FirstOrDefault();
        if (size == null)
            return list;

        var w = int.Parse(size.Element("width")?.Value ?? "0", CultureInfo.InvariantCulture);
        var h = int.Parse(size.Element("height")?.Value ?? "0", CultureInfo.InvariantCulture);
        if (w <= 0 || h <= 0)
            return list;

        foreach (var obj in doc.Descendants("object"))
        {
            var rawName = obj.Element("name")?.Value ?? "";
            var canonical = PcbVocYoloDataset.NormalizeDatasetClassName(rawName);
            if (string.IsNullOrEmpty(canonical))
                continue;

            var classId = PcbVocYoloDataset.GetYoloClassId(canonical);
            if (classId < 0)
                continue;

            var box = obj.Element("bndbox");
            if (box == null)
                continue;

            var xmin = double.Parse(box.Element("xmin")?.Value ?? "0", CultureInfo.InvariantCulture);
            var ymin = double.Parse(box.Element("ymin")?.Value ?? "0", CultureInfo.InvariantCulture);
            var xmax = double.Parse(box.Element("xmax")?.Value ?? "0", CultureInfo.InvariantCulture);
            var ymax = double.Parse(box.Element("ymax")?.Value ?? "0", CultureInfo.InvariantCulture);

            var defectType = PcbVocYoloDataset.MapClassNameToDefectType(canonical);
            list.Add(new DetectedDefect
            {
                DefectType = defectType,
                DefectTypeName = canonical,
                BoundingBox = new List<Point>
                {
                    new Point(xmin, ymin),
                    new Point(xmax, ymax),
                },
                Confidence = 1.0,
                Color = "#2E8B57",
                IsGroundTruth = true,
            });
        }

        return list;
    }

    public static void SavePredictionVocXml(
        string imagePath,
        IReadOnlyList<DetectedDefect> defects,
        string outputXmlPath,
        int imageWidth,
        int imageHeight)
    {
        var stem = Path.GetFileNameWithoutExtension(imagePath);
        var fileName = Path.GetFileName(imagePath);
        var folder = Path.GetDirectoryName(imagePath) ?? "";

        var root = new XElement(
            "annotation",
            new XElement("folder", folder),
            new XElement("filename", fileName),
            new XElement("path", imagePath),
            new XElement("source", new XElement("database", "PCB_Detection_WPF")),
            new XElement(
                "size",
                new XElement("width", imageWidth.ToString(CultureInfo.InvariantCulture)),
                new XElement("height", imageHeight.ToString(CultureInfo.InvariantCulture)),
                new XElement("depth", "3")),
            new XElement("segmented", "0"));

        foreach (var d in defects.Where(x => !x.IsGroundTruth))
        {
            if (d.BoundingBox == null || d.BoundingBox.Count < 2)
                continue;
            var x1 = (int)Math.Round(Math.Max(0, d.BoundingBox[0].X));
            var y1 = (int)Math.Round(Math.Max(0, d.BoundingBox[0].Y));
            var x2 = (int)Math.Round(Math.Min(imageWidth, d.BoundingBox[1].X));
            var y2 = (int)Math.Round(Math.Min(imageHeight, d.BoundingBox[1].Y));

            root.Add(
                new XElement(
                    "object",
                    new XElement("name", d.DefectTypeName),
                    new XElement("pose", "Unspecified"),
                    new XElement("truncated", "0"),
                    new XElement("difficult", "0"),
                    new XElement(
                        "bndbox",
                        new XElement("xmin", x1.ToString(CultureInfo.InvariantCulture)),
                        new XElement("ymin", y1.ToString(CultureInfo.InvariantCulture)),
                        new XElement("xmax", x2.ToString(CultureInfo.InvariantCulture)),
                        new XElement("ymax", y2.ToString(CultureInfo.InvariantCulture)))));
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        var dir = Path.GetDirectoryName(outputXmlPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        doc.Save(outputXmlPath, SaveOptions.None);
    }
}
