
using PCB_Detection_WPF.Core.Interfaces;
using System.IO;

namespace PCB_Detection_WPF.Services
{
    public class LogService : ILogService
    {
        private readonly string _logFilePath;

        public LogService()
        {
            var logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
            Directory.CreateDirectory(logDir);
            _logFilePath = Path.Combine(logDir, $"Log_{DateTime.Now:yyyyMMdd}.txt");
        }

        public void LogInfo(string message) => WriteLog("INFO", message);

        public void LogWarning(string message) => WriteLog("WARN", message);

        public void LogError(string message) => WriteLog("ERROR", message);

        public void LogError(string message, Exception exception) => WriteLog("ERROR", $"{message}\nException: {exception}");

        public void LogDebug(string message) => WriteLog("DEBUG", message);

        public string GetLogFilePath() => _logFilePath;

        private void WriteLog(string level, string message)
        {
            try
            {
                using (var writer = new StreamWriter(_logFilePath, true))
                {
                    writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}");
                }
            }
            catch { }
        }
    }
}
