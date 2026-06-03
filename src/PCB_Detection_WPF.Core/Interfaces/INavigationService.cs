
namespace PCB_Detection_WPF.Core.Interfaces
{
    public interface INavigationService
    {
        void NavigateTo(string viewName);
        void NavigateTo(string viewName, object parameter);
        void NavigateBack();
        void ClearNavigationHistory();
    }
}
