
namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface IDialogService
    {
        bool ShowConfirmation(string title, string message);
        void ShowInfo(string title, string message);
        void ShowWarning(string title, string message);
        void ShowError(string title, string message);
        string ShowOpenFileDialog(string filter, string title = "选择文件");
        List<string> ShowOpenFileDialogMulti(string filter, string title = "选择文件");
        string ShowOpenFolderDialog(string title = "选择文件夹", string defaultPath = null);
        string ShowSaveFileDialog(string filter, string title = "保存文件");
    }
}
