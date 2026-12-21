using Microsoft.UI.Xaml;

namespace RoutEx;

public partial class App : Application
{
    private MainWindow? _window;
    // Must be kept for the whole runtime, otherwise garbage collection releases the mutex.
    private static Mutex? _single;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Single instance: if RoutEx is already running (for example in the tray), its window appears.
        _single = new Mutex(true, @"Local\RoutEx.SingleInstance", out var first);
        if (!first)
        {
            TrayIcon.SignalRunningInstance();
            Environment.Exit(0);
            return;
        }

        _window = new MainWindow();
        _window.Activate();
        _window.HideIfStartMinimized();
    }
}
