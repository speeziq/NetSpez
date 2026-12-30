using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NetSpez.ViewModels;

namespace NetSpez;

// Application class. Loads the XAML resources and creates the main window.
public partial class App : Application
{
    // Called by Avalonia when the app starts. It loads App.axaml, which
    // defines the global theme and styles. Without this call, the styles
    // defined in XAML would not be applied.
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    // Called after Avalonia's framework is ready. On desktop, we create the
    // main window here and attach the MainViewModel as its DataContext, so
    // every binding in MainWindow.axaml points at that view model.
    // base.OnFrameworkInitializationCompleted() must still be called last.
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel()
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
