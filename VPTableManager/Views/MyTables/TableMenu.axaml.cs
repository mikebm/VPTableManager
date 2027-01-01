using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace VPTableManager.Views.MyTables;

public partial class TableMenu : MenuFlyout
{
    public TableMenu() => AvaloniaXamlLoader.Load(this);
}
