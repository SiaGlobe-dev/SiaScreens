/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;

namespace SiaScreens;

internal static class Program
{
    private static readonly string[] CrashLogs =
    {
        Path.Combine(AppContext.BaseDirectory, "crash.log"),
        Path.Combine(Path.GetTempPath(), "SiaScreens.crash.log"),
    };

    private static void LogCrash(string where, Exception? ex)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        foreach (var path in CrashLogs)
        {
            try { File.AppendAllText(path, line, System.Text.Encoding.UTF8); } catch { }
        }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        // Один экземпляр: если программа уже живёт в трее — просим её показать окно и уходим.
        using var single = new System.Threading.Mutex(true, @"Local\SiaScreens_SingleInstance", out var createdNew);
        if (!createdNew)
        {
            AskFirstInstanceToShowWindow();
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("AppDomain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogCrash("Task", e.Exception);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            LogCrash("Main", e);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

    /// Вторая копия: попросить первую показать окно. Порт — из config.json рядом с программой.
    private static void AskFirstInstanceToShowWindow()
    {
        try
        {
            var cfg = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(cfg)) return;

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cfg, System.Text.Encoding.UTF8));
            if (!doc.RootElement.TryGetProperty("port", out var portNode) || !portNode.TryGetInt32(out var port)) return;
            if (port <= 0) return;

            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            http.PostAsync($"http://127.0.0.1:{port}/api/window",
                new System.Net.Http.StringContent("{}", System.Text.Encoding.UTF8, "application/json"))
                .Wait(TimeSpan.FromSeconds(5));
        }
        catch { }
    }
}
