using System;
using System.IO;
using Avalonia;
using Avalonia.Logging;

namespace GeoTechSoftware.App;

internal static class Program
{
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "startup.log");

    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            File.WriteAllText(LogPath, $"=== START {DateTime.Now:O} ===\n");
            File.AppendAllText(LogPath, $"BaseDirectory: {AppContext.BaseDirectory}\n");
            File.AppendAllText(LogPath, $"Runtime: {Environment.Version}\n");
            File.AppendAllText(LogPath, $"OS: {Environment.OSVersion}\n");
            File.AppendAllText(LogPath, $"64-bit: {Environment.Is64BitProcess}\n");
        }
        catch { }

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try { File.AppendAllText(LogPath, $"[UNHANDLED] {e.ExceptionObject}\n"); } catch { }
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            try { File.AppendAllText(LogPath, $"[TASK-UNOBSERVED] {e.Exception}\n"); } catch { }
        };

        try
        {
            File.AppendAllText(LogPath, "Building Avalonia app...\n");
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            File.AppendAllText(LogPath, $"=== NORMAL EXIT {DateTime.Now:O} ===\n");
        }
        catch (Exception ex)
        {
            File.AppendAllText(LogPath, $"[CRASH] {ex}\n");
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace(LogEventLevel.Warning);
}