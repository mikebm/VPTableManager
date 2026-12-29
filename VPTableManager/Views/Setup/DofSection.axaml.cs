using Avalonia.Controls;
using VPTableManager.ViewModels;

namespace VPTableManager.Views.Setup;

public partial class DofSection : UserControl
{
    public DofSection() => InitializeComponent();

    // A sound card plugged in since the page was shown is listed without leaving the page.
    void OnDeviceListOpened(object? sender, EventArgs e) =>
        (DataContext as DofViewModel)?.RefreshSpeakers();
}
