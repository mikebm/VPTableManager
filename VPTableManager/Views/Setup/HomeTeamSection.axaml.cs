using Avalonia;
using Avalonia.Controls;
using VPTableManager.ViewModels;

namespace VPTableManager.Views.Setup;

public partial class HomeTeamSection : UserControl
{
    public HomeTeamSection() => InitializeComponent();

    // Setup is opened again: a table may have run meanwhile. Moving to this section is MainViewModel's to notice.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is HomeTeamViewModel { App.SetupSection: "hometeam" } vm)
        {
            _ = vm.RefreshAsync();
        }
    }
}
