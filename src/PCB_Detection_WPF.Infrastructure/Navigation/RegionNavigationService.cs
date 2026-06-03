
using PCB_Detection_WPF.Core.Interfaces;
using Prism.Regions;

namespace PCB_Detection_WPF.Infrastructure.Navigation
{
    public class RegionNavigationService : INavigationService
    {
        private readonly IRegionManager _regionManager;

        public RegionNavigationService(IRegionManager regionManager)
        {
            _regionManager = regionManager;
        }

        public void NavigateTo(string viewName)
        {
            var region = _regionManager.Regions["ContentRegion"];
            if (region != null)
            {
                region.RequestNavigate(viewName);
            }
        }

        public void NavigateTo(string viewName, object parameter)
        {
            var region = _regionManager.Regions["ContentRegion"];
            if (region != null)
            {
                var navigationParameters = new NavigationParameters();
                if (parameter != null)
                {
                    navigationParameters.Add("parameter", parameter);
                }
                region.RequestNavigate(viewName, navigationParameters);
            }
        }

        public void NavigateBack()
        {
            // Implementation for navigation back
        }

        public void ClearNavigationHistory()
        {
            // Implementation for clearing history
        }
    }
}
