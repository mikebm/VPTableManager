using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using VPTableManager.Services;
using VPTableManager.Views;

namespace VPTableManager;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            StartupLog.Mark("interface loaded");
            desktop.MainWindow = new MainWindow();
            StartupLog.Mark("window built");
        }

        // The safety net: an error nothing else caught is logged and shown, and the app keeps running.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            Report(e.Exception);
        };
        // A background task that failed with nobody waiting for it (found when it's garbage-collected).
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            Report(e.Exception);
        };

        // Work folders earlier runs couldn't delete (an install's unpacked download, ROM recordings).
        _ = Task.Run(() => TempLeftovers.Sweep(Path.GetTempPath(), TimeSpan.FromDays(1)));
        // What an update from VR Table Manager left behind.
        _ = Task.Run(() =>
        {
            LegacyInstall.RemoveOldFiles();
            LobbyShortcuts.Repoint();
        });

        base.OnFrameworkInitializationCompleted();
    }

    static string ErrorLog => AppSettings.ErrorLogPath;

    bool _showingError;

    /// <summary>Writes the error to errors.log and shows it (one dialog at a time; the rest are only logged).</summary>
    void Report(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataDir);
            File.AppendAllText(
                ErrorLog,
                $"{DateTime.Now:s} {ex}{Environment.NewLine}{Environment.NewLine}"
            );
        }
        catch
        { /* the dialog still says what happened */
        }

        Dispatcher.UIThread.Post(async () =>
        {
            if (
                _showingError
                || (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow
                    is not MainWindow { IsVisible: true } window
            )
            {
                return;
            }

            _showingError = true;
            try
            {
                var inner = ex is AggregateException { InnerExceptions.Count: 1 } agg
                    ? agg.InnerExceptions[0]
                    : ex;
                await window.ChoiceAsync(
                    "Something went wrong",
                    $"{inner.Message}\n\nVP Table Manager keeps running; what you were doing may not have finished. "
                        + $"The details are saved in {ErrorLog}.",
                    ["OK"],
                    ex.ToString()
                );
            }
            catch
            { /* the window is closing */
            }
            finally
            {
                _showingError = false;
            }
        });
    }
}
