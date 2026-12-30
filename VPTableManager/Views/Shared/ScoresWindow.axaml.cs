using Avalonia.Controls;
using Avalonia.Interactivity;

namespace VPTableManager.Views.Shared;

public partial class ScoresWindow : Window
{
    public ScoresWindow() => InitializeComponent();

    /// <summary>Another player's list starts at the top.</summary>
    void PartChanged(object? sender, SelectionChangedEventArgs e) =>
        ((sender as Control)?.Parent as DockPanel)
            ?.Children.OfType<ScrollViewer>()
            .FirstOrDefault()
            ?.ScrollToHome();

    void CloseClicked(object? sender, RoutedEventArgs e) => Close();
}
