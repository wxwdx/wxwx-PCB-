
using PCB_Detection_WPF.Core.Dataset;
using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Models;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace PCB_Detection_WPF.Services
{
    public class AnnotationService : IAnnotationService
    {
        private readonly Dictionary<string, List<DefectAnnotation>> _annotationsCache = new Dictionary<string, List<DefectAnnotation>>();

        public void LoadAnnotations(string filePath)
        {
            if (!File.Exists(filePath)) return;

            try
            {
                var doc = XDocument.Load(filePath);
                var imageName = Path.GetFileNameWithoutExtension(filePath);
                var annotations = new List<DefectAnnotation>();

                foreach (var obj in doc.Descendants("object"))
                {
                    var defectType = ParseDefectType(obj.Element("name")?.Value);
                    var bndbox = obj.Element("bndbox");
                    if (bndbox != null)
                    {
                        var annotation = new DefectAnnotation
                        {
                            DefectType = defectType,
                            Color = GetDefectColor(defectType),
                            Points = new List<Point>
                            {
                                new Point(int.Parse(bndbox.Element("xmin")?.Value ?? "0"), int.Parse(bndbox.Element("ymin")?.Value ?? "0")),
                                new Point(int.Parse(bndbox.Element("xmax")?.Value ?? "0"), int.Parse(bndbox.Element("ymax")?.Value ?? "0"))
                            }
                        };
                        annotations.Add(annotation);
                    }
                }
                _annotationsCache[imageName] = annotations;
            }
            catch { }
        }

        public void SaveAnnotations(string filePath, List<DefectAnnotation> annotations)
        {
            var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"));
            var annotationElement = new XElement("annotation");

            foreach (var ann in annotations)
            {
                var objElement = new XElement("object");
                objElement.Add(new XElement("name", ann.DefectType.ToString()));
                objElement.Add(new XElement("pose", "Unspecified"));
                objElement.Add(new XElement("truncated", "0"));
                objElement.Add(new XElement("difficult", "0"));

                if (ann.Points.Count >= 2)
                {
                    var bndbox = new XElement("bndbox");
                    bndbox.Add(new XElement("xmin", ann.Points[0].X));
                    bndbox.Add(new XElement("ymin", ann.Points[0].Y));
                    bndbox.Add(new XElement("xmax", ann.Points[1].X));
                    bndbox.Add(new XElement("ymax", ann.Points[1].Y));
                    objElement.Add(bndbox);
                }
                annotationElement.Add(objElement);
            }
            doc.Add(annotationElement);
            doc.Save(filePath);
        }

        public List<DefectAnnotation> GetAnnotations(string imagePath)
        {
            var imageName = Path.GetFileNameWithoutExtension(imagePath);
            return _annotationsCache.TryGetValue(imageName, out var annotations) ? annotations : new List<DefectAnnotation>();
        }

        public void AddAnnotation(DefectAnnotation annotation)
        {
            // Implementation
        }

        public void RemoveAnnotation(string annotationId)
        {
            // Implementation
        }

        public void UpdateAnnotation(DefectAnnotation annotation)
        {
            // Implementation
        }

        public List<ImageData> LoadImagesFromDirectory(string directoryPath)
        {
            var images = new List<ImageData>();
            if (!Directory.Exists(directoryPath)) return images;

            var imageExtensions = new[] { ".jpg", ".jpeg", ".png", ".bmp" };
            var files = Directory.GetFiles(directoryPath)
                .Where(f => imageExtensions.Contains(Path.GetExtension(f).ToLower()))
                .ToList();

            foreach (var file in files)
            {
                var imageData = new ImageData
                {
                    FilePath = file,
                    FileName = Path.GetFileName(file),
                    OriginalPath = file,
                    FileSize = new FileInfo(file).Length
                };

                var xmlPath = Path.ChangeExtension(file, ".xml");
                if (File.Exists(xmlPath))
                {
                    LoadAnnotations(xmlPath);
                    imageData.Annotations = GetAnnotations(file);
                    imageData.HasDefects = imageData.Annotations.Any();
                    imageData.Status = imageData.HasDefects ? "已标注" : "未标注";
                }
                images.Add(imageData);
            }
            return images;
        }

        public void ExportAnnotationsToVOC(string outputPath, List<ImageData> images)
        {
            Directory.CreateDirectory(Path.Combine(outputPath, "Annotations"));
            Directory.CreateDirectory(Path.Combine(outputPath, "JPEGImages"));

            foreach (var image in images)
            {
                var destImage = Path.Combine(outputPath, "JPEGImages", image.FileName);
                var destXml = Path.Combine(outputPath, "Annotations", Path.ChangeExtension(image.FileName, ".xml"));

                File.Copy(image.FilePath, destImage, true);
                SaveAnnotations(destXml, image.Annotations);
            }
        }

        public void ImportAnnotationsFromVOC(string vocPath, List<ImageData> images)
        {
            var annotationsPath = Path.Combine(vocPath, "Annotations");
            if (!Directory.Exists(annotationsPath)) return;

            foreach (var image in images)
            {
                var xmlPath = Path.Combine(annotationsPath, Path.ChangeExtension(image.FileName, ".xml"));
                if (File.Exists(xmlPath))
                {
                    LoadAnnotations(xmlPath);
                    image.Annotations = GetAnnotations(image.FilePath);
                }
            }
        }

        private DefectType ParseDefectType(string typeName) =>
            PcbVocYoloDataset.MapClassNameToDefectType(typeName?.Replace(" ", ""));

        private string GetDefectColor(DefectType type)
        {
            var colors = new Dictionary<DefectType, string>
            {
                { DefectType.MissingHole, "#FF0000" },
                { DefectType.MouseBite, "#FFA500" },
                { DefectType.OpenCircuit, "#00FF00" },
                { DefectType.Short, "#0000FF" },
                { DefectType.Spur, "#FF00FF" },
                { DefectType.CopperExposure, "#00FFFF" },
                { DefectType.SolderBall, "#808080" },
                { DefectType.SolderBridge, "#800080" },
                { DefectType.ComponentMissing, "#808000" },
                { DefectType.ComponentMisalignment, "#008080" },
                { DefectType.Tombstone, "#FFD700" },
                { DefectType.LiftedLead, "#FF69B4" },
                { DefectType.ColdSolder, "#7CFC00" },
                { DefectType.SolderSplash, "#FF4500" },
                { DefectType.Contamination, "#9370DB" },
                { DefectType.Crack, "#2F4F4F" },
                { DefectType.Delamination, "#FFB6C1" },
                { DefectType.Warpage, "#00CED1" }
            };
            return colors.TryGetValue(type, out var color) ? color : "#FF0000";
        }
    }
}
