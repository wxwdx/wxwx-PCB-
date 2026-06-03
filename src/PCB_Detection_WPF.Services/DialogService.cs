using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using PCB_Detection_WPF.Core.Interfaces;
using System.Collections.Generic;

namespace PCB_Detection_WPF.Services
{
    public class DialogService : IDialogService
    {
        public bool ShowConfirmation(string title, string message)
        {
            return System.Windows.MessageBox.Show(message, title, 
                System.Windows.MessageBoxButton.YesNo, 
                System.Windows.MessageBoxImage.Question) == System.Windows.MessageBoxResult.Yes;
        }

        public void ShowInfo(string title, string message)
        {
            System.Windows.MessageBox.Show(message, title, 
                System.Windows.MessageBoxButton.OK, 
                System.Windows.MessageBoxImage.Information);
        }

        public void ShowWarning(string title, string message)
        {
            System.Windows.MessageBox.Show(message, title, 
                System.Windows.MessageBoxButton.OK, 
                System.Windows.MessageBoxImage.Warning);
        }

        public void ShowError(string title, string message)
        {
            System.Windows.MessageBox.Show(message, title, 
                System.Windows.MessageBoxButton.OK, 
                System.Windows.MessageBoxImage.Error);
        }

        public string ShowOpenFileDialog(string filter, string title = "选择文件")
        {
            var dialog = new OpenFileDialog
            {
                Filter = filter,
                Title = title,
                CheckFileExists = true
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public List<string> ShowOpenFileDialogMulti(string filter, string title = "选择文件")
        {
            var dialog = new OpenFileDialog
            {
                Filter = filter,
                Title = title,
                CheckFileExists = true,
                Multiselect = true
            };
            return dialog.ShowDialog() == true ? dialog.FileNames.ToList() : new List<string>();
        }

        public string ShowOpenFolderDialog(string title = "选择文件夹", string defaultPath = null)
        {
            using (var dialog = new CommonOpenFileDialog())
            {
                dialog.IsFolderPicker = true;
                dialog.Title = title;
                if (!string.IsNullOrEmpty(defaultPath) && System.IO.Directory.Exists(defaultPath))
                {
                    dialog.DefaultDirectory = defaultPath;
                    dialog.InitialDirectory = defaultPath;
                }
                return dialog.ShowDialog() == CommonFileDialogResult.Ok ? dialog.FileName : null;
            }
        }

        public string ShowSaveFileDialog(string filter, string title = "保存文件")
        {
            var dialog = new SaveFileDialog
            {
                Filter = filter,
                Title = title
            };
            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }
    }
}
