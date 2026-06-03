
namespace PCB_Detection_WPF.Core.Enums
{
    public enum DefectType
    {
        MissingHole,
        MouseBite,
        OpenCircuit,
        Short,
        Spur,
        CopperExposure,
        SolderBall,
        SolderBridge,
        ComponentMissing,
        ComponentMisalignment,
        Tombstone,
        LiftedLead,
        ColdSolder,
        SolderSplash,
        Contamination,
        Crack,
        Delamination,
        Warpage
    }

    public enum DetectionMethod
    {
        OpenCV,
        Halcon,
        YOLO
    }

    public enum AnnotationMode
    {
        DrawRectangle,
        DrawPolygon,
        Select,
        Move,
        Delete
    }

    public enum TaskStatus
    {
        Created,
        Annotating,
        Training,
        Trained,
        Testing,
        Completed
    }
}
