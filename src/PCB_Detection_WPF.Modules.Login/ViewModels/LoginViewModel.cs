
using PCB_Detection_WPF.Core.Interfaces;
using PCB_Detection_WPF.Core.Mvvm;

namespace PCB_Detection_WPF.Modules.Login.ViewModels
{
    public class LoginViewModel : ViewModelBase
    {
        private readonly IDialogService _dialogService;

        private string _username = "";
        private string _password = "";
        private bool _isOnlineMode = true;
        private bool _isOfflineMode = false;
        private string _statusMessage = "请输入用户名和密码";

        public string Username
        {
            get => _username;
            set => SetProperty(ref _username, value);
        }

        public string Password
        {
            get => _password;
            set => SetProperty(ref _password, value);
        }

        public bool IsOnlineMode
        {
            get => _isOnlineMode;
            set
            {
                SetProperty(ref _isOnlineMode, value);
                IsOfflineMode = !value;
            }
        }

        public bool IsOfflineMode
        {
            get => _isOfflineMode;
            set
            {
                SetProperty(ref _isOfflineMode, value);
                IsOnlineMode = !value;
            }
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public DelegateCommand LoginCommand { get; }

        public LoginViewModel(IDialogService dialogService)
        {
            _dialogService = dialogService;
            LoginCommand = new DelegateCommand(Login);
        }

        private void Login()
        {
            if (string.IsNullOrEmpty(Username) || string.IsNullOrEmpty(Password))
            {
                StatusMessage = "请输入用户名和密码";
                return;
            }

            if (IsOfflineMode)
            {
                if (Username == "offline" && Password == "offline")
                {
                    StatusMessage = "离线登录成功";
                    _dialogService.ShowInfo("登录成功", "欢迎使用PCB缺陷检测系统（离线模式）");
                }
                else
                {
                    StatusMessage = "离线用户名或密码错误";
                }
            }
            else
            {
                if ((Username == "admin" && Password == "admin") ||
                    (Username == "engineer" && Password == "engineer"))
                {
                    StatusMessage = "在线登录成功";
                    _dialogService.ShowInfo("登录成功", $"欢迎, {Username}");
                }
                else
                {
                    StatusMessage = "用户名或密码错误";
                }
            }
        }
    }
}
