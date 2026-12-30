using Avalonia;

namespace NetSpez;

// Entry point of the application. Contains only startup code.
internal static class Program
{
    // The standard .NET entry point. Marked [STAThread] because Avalonia's
    // UI thread model (and Windows GUI in general) requires a single-threaded apartment.
    // It builds the Avalonia app and starts the classic desktop lifetime,
    // which runs the window loop until the user closes the application.
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Creates and configures the AppBuilder used by both the real app and
    // any design-time tooling. UsePlatformDetect selects the right windowing
    // backend (Windows, Linux, macOS) automatically. LogToTrace sends
    // Avalonia's internal logs to the Debug/Trace output for troubleshooting.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
