using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using VPTableManager.ViewModels;

namespace VPTableManager.Views.MyTables;

public partial class TableCard : UserControl
{
    bool _isClicked;

    public TableCard()
    {
        InitializeComponent();
        // Lit while the buttons or keys have it (not after a mouse click), see "card.picked" in App.axaml.
        GotFocus += (_, e) =>
        {
            if (e.NavigationMethod != NavigationMethod.Pointer)
            {
                Classes.Set("picked", true);
                ShowInPanel();
            }
        };
        // A clicked card takes the focus, and the list would scroll to show all of it. With the panel on, the cards stay
        // where they are.
        AddHandler(
            PointerPressedEvent,
            (_, _) =>
            {
                _isClicked = DataContext is InstalledItem { Owner.Library.ShowPanel: true };
                Dispatcher.UIThread.Post(() => _isClicked = false);
            },
            RoutingStrategies.Tunnel
        );
        AddHandler(RequestBringIntoViewEvent, (_, e) => e.Handled |= _isClicked);
        // A click on a button doesn't get here: the button takes it.
        PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                ShowInPanel();
            }
        };
        LostFocus += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsKeyboardFocusWithin)
                {
                    Classes.Set("picked", false);
                }
            });
    }

    /// <summary>The table panel, when it's on, shows this card's table.</summary>
    void ShowInPanel()
    {
        if (DataContext is InstalledItem item)
        {
            item.Owner?.Library.ShowInPanel(item);
        }
    }
}
