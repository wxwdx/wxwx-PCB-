
using PCB_Detection_WPF.Core.Enums;
using PCB_Detection_WPF.Core.Models;

namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface IAnnotationService
    {
        void LoadAnnotations(string filePath);
        void SaveAnnotations(string filePath, List<DefectAnnotation> annotations);
        List<DefectAnnotation> GetAnnotations(string imagePath);
        void AddAnnotation(DefectAnnotation annotation);
        void RemoveAnnotation(string annotationId);
        void UpdateAnnotation(DefectAnnotation annotation);
        List<ImageData> LoadImagesFromDirectory(string directoryPath);
        void ExportAnnotationsToVOC(string outputPath, List<ImageData> images);
        void ImportAnnotationsFromVOC(string vocPath, List<ImageData> images);
    }
}
