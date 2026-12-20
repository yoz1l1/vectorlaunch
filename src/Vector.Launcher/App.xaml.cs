using System.IO;
using System.Text;
using System.Windows;

namespace Vector.Launcher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            StartupLog.Write("Необработанная ошибка WPF UI.", args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var exception = args.ExceptionObject as Exception
                ?? new Exception(args.ExceptionObject?.ToString() ?? "Unknown fatal error");
            StartupLog.Write("Критическая ошибка приложения.", exception);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            StartupLog.Write("Необработанная фоновая задача.", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
    }
}

internal static class StartupLog
{
    private static readonly object Sync = new();

    private static string LogPath
    {
        get
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var directory = Path.Combine(localAppData, "VectorLauncher", "Logs");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "startup.log");
        }
    }

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var builder = new StringBuilder();
            builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
            builder.Append(" | ");
            builder.AppendLine(message);
            if (exception is not null)
                builder.AppendLine(exception.ToString());

            lock (Sync)
                File.AppendAllText(LogPath, builder.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Logging must never prevent the launcher from opening.
        }
    }
}