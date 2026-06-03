
using Prism.Ioc;
using Prism.Modularity;
using Prism.Regions;
using PCB_Detection_WPF.Modules.Training.Views;

namespace PCB_Detection_WPF.Modules.Training
{
    public class TrainingModule : IModule
    {
        public void OnInitialized(IContainerProvider containerProvider)
        {
            var regionManager = containerProvider.Resolve<IRegionManager>();
        }

        public void RegisterTypes(IContainerRegistry containerRegistry)
        {
            containerRegistry.RegisterForNavigation<TrainingView>();
        }
    }
}
