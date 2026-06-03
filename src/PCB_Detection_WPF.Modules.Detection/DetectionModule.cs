
using Prism.Ioc;
using Prism.Modularity;
using Prism.Regions;
using PCB_Detection_WPF.Modules.Detection.Views;

namespace PCB_Detection_WPF.Modules.Detection
{
    public class DetectionModule : IModule
    {
        public void OnInitialized(IContainerProvider containerProvider)
        {
            var regionManager = containerProvider.Resolve<IRegionManager>();
        }

        public void RegisterTypes(IContainerRegistry containerRegistry)
        {
            containerRegistry.RegisterForNavigation<DetectionView>();
        }
    }
}
