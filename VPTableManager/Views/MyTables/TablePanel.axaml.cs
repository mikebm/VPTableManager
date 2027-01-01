using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using VPTableManager.ViewModels;

namespace VPTableManager.Views.MyTables;

public partial class TablePanel : UserControl
{
    LibraryViewModel? _library;

    public TablePanel()
    {
        InitializeComponent();
        // The ✕ moves up with the picture, so it never covers the buttons below it.
        Scroll.ScrollChanged += (_, _) =>
            Close.RenderTransform = new TranslateTransform(0, -Scroll.Offset.Y);
        DataContextChanged += (_, _) =>
        {
            if (_library != null)
            {
                _library.PropertyChanged -= LibraryChanged;
            }
            _library = DataContext as LibraryViewModel;
            if (_library != null)
            {
                _library.PropertyChanged += LibraryChanged;
            }
        };
    }

    /// <summary>Another table starts at the top.</summary>
    void LibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.PanelItem))
        {
            Scroll.ScrollToHome();
            Close.RenderTransform = null;
        }
    }
}
