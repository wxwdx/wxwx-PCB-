
using Prism.Ioc;
using Prism.Modularity;
using Prism.Regions;
using PCB_Detection_WPF.Modules.Annotation.Views;

namespace PCB_Detection_WPF.Modules.Annotation
{
    public class AnnotationModule : IModule
    {
        public void OnInitialized(IContainerProvider containerProvider)
        {
            var regionManager = containerProvider.Resolve<IRegionManager>();
        }

        public void RegisterTypes(IContainerRegistry containerRegistry)
        {
            containerRegistry.RegisterForNavigation<AnnotationView>();
        }
    }
}
