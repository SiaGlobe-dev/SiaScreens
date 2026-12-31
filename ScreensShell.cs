/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Win32;
using SiaGlobe.UI.Kit;
using SiaGlobe.UI.Kit.Composition;
using SiaGlobe.UI.Kit.Contracts;
using SiaGlobe.UI.Kit.Windows;

namespace SiaScreens;

public partial class App : Application
{
    internal static bool IsShuttingDown;
    private TrayIcon? _tray;
    private MainWindow? _window;
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    internal static WindowIcon? LoadAppIcon()
    {
        try { using var raw = typeof(App).Assembly.GetManifestResourceStream("SiaScreens.Assets.icon.ico"); if (raw is null) return null; var ms = new MemoryStream(); raw.CopyTo(ms); ms.Position = 0; return new WindowIcon(ms); } catch { return null; }
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string baseDir = AppContext.BaseDirectory; var host = new ScreensProgramHost(Path.Combine(baseDir, "lang"));
            var asm = typeof(App).Assembly; string mr = asm.GetManifestResourceNames().Single(n => n.EndsWith("ui.manifest.json", StringComparison.Ordinal)); string json;
            using (Stream s = asm.GetManifestResourceStream(mr) ?? throw new InvalidOperationException("ui.manifest.json не встроен")) using (var r = new StreamReader(s, Encoding.UTF8)) json = r.ReadToEnd();
            var runtime = SiaUiBootstrap.Use(SiaManifestLoader.Load(json), host, Path.Combine(baseDir, "ui.json"), Path.Combine(baseDir, "config.json")); runtime.ApplyToApplication();
            var icon = LoadAppIcon(); _window = new MainWindow(runtime, host); if (icon is not null) _window.Icon = icon; desktop.MainWindow = _window;
            var menu = new NativeMenu(); var open = new NativeMenuItem(host["tray.open"]); open.Click += (_, _) => ShowMainWindow(); menu.Add(open); menu.Add(new NativeMenuItemSeparator()); var exit = new NativeMenuItem(host["tray.exit"]); exit.Click += (_, _) => { IsShuttingDown = true; desktop.Shutdown(); }; menu.Add(exit);
            _tray = new TrayIcon { Icon = icon, ToolTipText = host["tray.tooltip"], IsVisible = true, Menu = menu }; _tray.Clicked += (_, _) => ShowMainWindow(); var icons = new TrayIcons(); TrayIcon.SetIcons(this, icons); icons.Add(_tray);
            _window.WindowState = WindowState.Maximized; _window.Show(); desktop.Exit += (_, _) => { _window?.StopWork(); _tray?.Dispose(); _tray = null; };
        }
        base.OnFrameworkInitializationCompleted();
    }
    internal void ShowMainWindow() { if (_window is null) return; if (!_window.IsVisible) _window.Show(); if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal; _window.WindowState = WindowState.Maximized; _window.Activate(); }
}

public sealed class ScreensProgramHost : ISiaProgramHost
{
    private readonly Dictionary<string, Dictionary<string, string>> _t = new(StringComparer.OrdinalIgnoreCase); private string _lang = "ru";
    public ScreensProgramHost(string dir)
    {
        foreach (string code in new[] { "ru", "en", "zh" }) { string p = Path.Combine(dir, code + ".json"); if (!File.Exists(p)) continue; try { using var d = JsonDocument.Parse(File.ReadAllText(p)); var t = new Dictionary<string, string>(); foreach (var x in d.RootElement.GetProperty("strings").EnumerateObject()) t[x.Name] = x.Value.GetString() ?? x.Name; _t[code] = t; } catch { } }
    }
    public string this[string key] { get { if (_t.TryGetValue(_lang, out var t) && t.TryGetValue(key, out var v)) return v; if (_t.TryGetValue("ru", out var ru) && ru.TryGetValue(key, out var r)) return r; return key; } }
    public string ApplicationId => "SiaScreens"; public string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.87";
    public string BuildMode
    {
        get
        {
#if DEBUG
            return "debug";
#else
            return "release";
#endif
        }
    }
    public string BuildTime => "—"; public string BookNumber => "SiaScreens"; public string GetText(string k) => this[k];
    public string FormatText(string k, params object[] a) { try { return string.Format(CultureInfo.InvariantCulture, this[k], a); } catch { return this[k]; } }
    public void SetLanguage(string l) { l = (l ?? "").Trim().ToLowerInvariant(); if (_t.ContainsKey(l)) _lang = l; }
    public string PipeName => "sia.screens"; public int CommandCount => 0; public event Action<int>? CommandCountChanged { add { } remove { } }
    public string? ExecuteCommand(string cmd) { if (cmd != SiaBuiltInCommands.UpdatesCheck) return null; return Updates.TryOpen() ? this["settings.update_started"] : this["settings.update_missing"]; }
    public void WriteLog(string m) { }
}
internal static class Updates
{
    public static bool TryOpen() { try { string app = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar); string root = Directory.GetParent(app)?.FullName ?? app; string setup = Path.Combine(root, "SiaSetup-Utils-User.exe"); if (!File.Exists(setup)) return false; System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(setup) { WorkingDirectory = root, UseShellExecute = true }); return true; } catch { return false; } }
}

public sealed class MainWindow : SiaShellWindow
{
    private readonly SiaUiRuntime _runtime; private readonly ScreensProgramHost _host; private readonly SettingsModel _cfg; private readonly Capturer _capturer;
    private readonly string _dir; private readonly TextBlock _status = new(), _data = new(), _hint = new();
    private readonly CheckBox _enabled = new(), _autostart = new(); private DispatcherTimer? _timer; private System.Net.HttpListener? _http;
    private bool _busy;
    public MainWindow(SiaUiRuntime runtime, ScreensProgramHost host) : base(runtime)
    {
        _runtime = runtime; _host = host; _dir = AppContext.BaseDirectory; _cfg = SettingsModel.Load(_dir); _capturer = new Capturer(_cfg);
        Width = 1180; Height = 860; MinWidth = 940; MinHeight = 680; Body = BuildBody();
        _enabled.IsChecked = _cfg.Enabled; _autostart.IsChecked = AutostartOn();
        Opened += (_, _) => { ApplyTexts(); Refresh(); _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; _timer.Tick += (_, _) => Tick(); _timer.Start(); StartApi(); };
        Closing += (_, e) => { if (!App.IsShuttingDown) { e.Cancel = true; Hide(); } }; Closed += (_, _) => StopWork();
    }
    protected override void OnRuntimeChanged() { base.OnRuntimeChanged(); ApplyTexts(); }
    private Control BuildBody()
    {
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 24), Spacing = 12 };
        root.Children.Add(new TextBlock { Text = "SiaScreens", FontSize = 30, FontWeight = FontWeight.Bold });
        _status.FontSize = 20; _status.FontWeight = FontWeight.SemiBold; _data.TextWrapping = TextWrapping.Wrap; _hint.TextWrapping = TextWrapping.Wrap; _hint.FontSize = 17;
        root.Children.Add(_status); root.Children.Add(_data);
        _enabled.FontSize = 19; _enabled.IsCheckedChanged += (_, _) => { if (_enabled.IsChecked != _cfg.Enabled) { _cfg.Enabled = _enabled.IsChecked == true; _cfg.Save(_dir); Refresh(); } };
        root.Children.Add(_enabled);
        _autostart.FontSize = 19; _autostart.IsCheckedChanged += (_, _) => { if (_autostart.IsChecked == true) SetAutostart(true); else SetAutostart(false); };
        root.Children.Add(_autostart);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var shot = new Button { Content = "Сделать снимок сейчас", Classes = { "primary" }, FontSize = 18, Padding = new Thickness(22, 12) }; shot.Click += (_, _) => ShotNow(); row.Children.Add(shot);
        root.Children.Add(row); root.Children.Add(_hint);
        return new ScrollViewer { Content = root, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    }
    private void ApplyTexts() { _enabled.Content = _host["main.enabled"]; _autostart.Content = _host["main.autostart"]; _hint.Text = _host["main.ready"]; }
    private void Refresh() { _status.Text = _host[_cfg.Enabled ? "main.status_on" : "main.status_off"]; _data.Text = _host.FormatText("main.data_fmt", _cfg.TargetDir(_dir), _capturer.Shots, _capturer.LastError); }
    private void Tick()
    {
        if (_busy || !_cfg.Enabled) return;
        if (_cfg.PauseOnBrowser && _capturer.BrowserInForeground()) return;
        _busy = true; try { string? file = _capturer.Capture(_dir); if (file is not null) { _hint.Text = _host.FormatText("main.saved_fmt", file); Refresh(); } }
        catch (Exception ex) { _hint.Text = ex.Message; } finally { _busy = false; }
    }
    private void ShotNow() { _busy = true; try { string? file = _capturer.Capture(_dir, force: true); _hint.Text = file is null ? _host["main.not_changed"] : _host.FormatText("main.saved_fmt", file); Refresh(); } catch (Exception ex) { _hint.Text = ex.Message; } finally { _busy = false; } }
    public void StopWork() { _timer?.Stop(); _capturer.Dispose(); try { _http?.Stop(); } catch { } _http = null; }
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool AutostartOn() { try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("SiaScreens") is string; } catch { return false; } }
    private static void SetAutostart(bool on) { try { using var k = Registry.CurrentUser.CreateSubKey(RunKey, true); if (on) k.SetValue("SiaScreens", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("SiaScreens", false); } catch { } }
    private void StartApi()
    {
        if (_http is not null) return;
        try { _http = new System.Net.HttpListener(); _http.Prefixes.Add($"http://127.0.0.1:{_cfg.Port}/"); _http.Start(); _ = Task.Run(ApiLoopAsync); } catch { _http = null; }
    }
    private async Task ApiLoopAsync()
    {
        while (_http is { IsListening: true })
        {
            System.Net.HttpListenerContext ctx; try { ctx = await _http.GetContextAsync(); } catch { break; }
            try
            {
                string path = ctx.Request.Url?.AbsolutePath ?? "/"; string body; int code = 200;
                switch (path)
                {
                    case "/api/state": body = new JsonObject { ["program"] = "SiaScreens", ["version"] = _host.Version, ["mode"] = _host.BuildMode, ["enabled"] = _cfg.Enabled, ["shots"] = _capturer.Shots, ["last_error"] = _capturer.LastError }.ToJsonString(); break;
                    case "/api/version": body = new JsonObject { ["program"] = "SiaScreens", ["version"] = _host.Version }.ToJsonString(); break;
                    case "/api/window": Dispatcher.UIThread.Post(() => (Application.Current as App)?.ShowMainWindow()); body = "{\"ok\":true}"; break;
                    case "/api/shot": string outPath = ctx.Request.QueryString["out"] ?? ""; body = Dispatcher.UIThread.InvokeAsync(() => CaptureScreenshot(outPath)).GetAwaiter().GetResult().ToJsonString(); break;
                    default: body = "{\"ok\":false}"; code = 404; break;
                }
                byte[] bytes = Encoding.UTF8.GetBytes(body); ctx.Response.StatusCode = code; ctx.Response.ContentType = "application/json; charset=utf-8"; await ctx.Response.OutputStream.WriteAsync(bytes); ctx.Response.Close();
            }
            catch { try { ctx.Response.Close(); } catch { } }
        }
    }
    private JsonObject CaptureScreenshot(string path)
    {
        try { int w = Math.Max(1, (int)Math.Ceiling(Bounds.Width)), h = Math.Max(1, (int)Math.Ceiling(Bounds.Height)); using var bmp = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96)); bmp.Render(this); string full = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(full)!); bmp.Save(full); return new JsonObject { ["ok"] = true, ["path"] = full }; } catch (Exception ex) { return new JsonObject { ["ok"] = false, ["error"] = ex.Message }; }
    }
}
