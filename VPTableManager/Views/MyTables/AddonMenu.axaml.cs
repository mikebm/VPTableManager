using Avalonia.Controls;

namespace VPTableManager.Views.MyTables;

public partial class AddonMenu : MenuItem
{
    public AddonMenu() => InitializeComponent();

    /// <summary>Styled as any other menu item.</summary>
    protected override Type StyleKeyOverride => typeof(MenuItem);
}
