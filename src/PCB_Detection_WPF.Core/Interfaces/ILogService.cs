
namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface ILogService
    {
        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message);
        void LogError(string message, Exception exception);
        void LogDebug(string message);
        string GetLogFilePath();
    }
}
