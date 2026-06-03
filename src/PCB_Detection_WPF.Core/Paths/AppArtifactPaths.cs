namespace PCB_Detection_WPF.Core.Paths;

/// <summary>
/// 將訓練產物、檢測匯出集中在使用者文件目錄，避免散落在程式 exe 旁難以查找。
/// </summary>
public static class AppArtifactPaths
{
    public const string RootFolderName = "PCB_Detection_WPF";

    public static string RootDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), RootFolderName);

    public static string RunsDirectory => Path.Combine(RootDirectory, "runs");

    public static string PredictionsDirectory => Path.Combine(RootDirectory, "predictions");

    /// <summary>建立一次檢測匯出目錄：…/predictions/pred_yyyyMMdd_HHmmss/{xml,viz}</summary>
    public static string CreateDetectionRunDirectory()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var root = Path.Combine(PredictionsDirectory, "pred_" + stamp);
        Directory.CreateDirectory(Path.Combine(root, "xml"));
        Directory.CreateDirectory(Path.Combine(root, "viz"));
        return root;
    }

    /// <summary>建議的單次訓練輸出目錄：…/runs/run_yyyyMMdd_HHmmss</summary>
    public static string CreateTrainingRunDirectory()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var root = Path.Combine(RunsDirectory, "run_" + stamp);
        Directory.CreateDirectory(root);
        return root;
    }
}
