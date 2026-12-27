using DaywardGallery.Presentation.Gallery;
using Microsoft.UI.Dispatching;
using Controls = Microsoft.UI.Xaml.Controls;
using Xaml = Microsoft.UI.Xaml;

namespace DaywardGallery;

/// <summary>
/// Starts the WinUI dispatcher and provides XAML metadata for templates created in code.
/// </summary>
internal sealed class App(IServiceProvider services) : Xaml.Application, Xaml.Markup.IXamlMetadataProvider
{
    // Code-created views need the control metadata provider for runtime XAML templates.
    private readonly Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider _metadata = new();

    public Xaml.Markup.IXamlType GetXamlType(Type type) => _metadata.GetXamlType(type);
    public Xaml.Markup.IXamlType GetXamlType(string fullName) => _metadata.GetXamlType(fullName);
    public Xaml.Markup.XmlnsDefinition[] GetXmlnsDefinitions() => _metadata.GetXmlnsDefinitions();

    internal static int StartWinUI(IServiceProvider services)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Start(initialization =>
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(queue));
            _ = new App(services);
        });
        return 0;
    }

    protected override void OnLaunched(Xaml.LaunchActivatedEventArgs args)
    {
        Resources.MergedDictionaries.Add(new Controls.XamlControlsResources());
        new GalleryWindow(services).Open();
    }
}
