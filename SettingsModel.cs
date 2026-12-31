/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaScreens;

/// Область экрана, которую не считаем изменением: часы, счётчики, мигающие курсоры.
public sealed class Zone
{
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; } = 100;
    public bool On { get; set; } = true;
    public string Name { get; set; } = "";

    public string Caption => string.IsNullOrWhiteSpace(Name) ? "Зона покоя" : Name;
}

/// Настройки снимков экрана — те же ключи, что в оригинальной Rust-версии.
public sealed class SettingsModel
{
    public string Program = "SiaScreens";
    public string Version = "";
    public int Port = 48831;

    public bool Enabled = true;

    // Как сравниваем кадры
    public int ChangeThreshold = 4000;   // сколько пикселей должно измениться
    public int Tile = 32;                // размер плитки сравнения
    public int DebounceMs = 0;           // пауза, чтобы картинка «устоялась»
    public int MinIntervalMs = 2000;     // не чаще, чем раз в столько

    // Файлы
    public string Format = "jpeg";
    public int JpegQuality = 70;
    public int StorageLimitMb = 2048;

    // Мышь
    public bool MouseEnabled = true;
    public int MouseThresholdPx = 12;
    public int MouseIntervalS = 5;

    // Поведение
    public bool PauseOnBrowser = true;
    public bool TrayIcon = true;
    public bool Autostart = false;
    public string PcLabel = "";
    public string ScreensDir = "";

    public List<Zone> Zones = new();

    /// Первый запуск на этом ПК: программа открывается СВЁРНУТОЙ, чтобы не
    /// закрывать собой экран (она и так живёт в трее). После первого старта флаг
    /// снимается и пишется в config.json.
    public bool FirstRun = false;

    public static string PathFor(string dir) => Path.Combine(dir, "config.json");

    /// Папка снимков: <корень>\<ПК>\<год-месяц>\<год-месяц-день> — как в оригинале.
    public string TargetDir(string appDir)
    {
        var root = string.IsNullOrWhiteSpace(ScreensDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SiaScreens")
            : ScreensDir;

        var label = string.IsNullOrWhiteSpace(PcLabel) ? Environment.MachineName : PcLabel.Trim();
        try { label = string.Concat(label.Split(Path.GetInvalidFileNameChars())); } catch { }

        var now = DateTime.Now;
        return Path.Combine(root, label, now.ToString("yyyy-MM"), now.ToString("yyyy-MM-dd"));
    }

    /// Корень дерева снимков (без даты).
    public string RootDir(string appDir)
    {
        var root = string.IsNullOrWhiteSpace(ScreensDir)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SiaScreens")
            : ScreensDir;

        var label = string.IsNullOrWhiteSpace(PcLabel) ? Environment.MachineName : PcLabel.Trim();
        try { label = string.Concat(label.Split(Path.GetInvalidFileNameChars())); } catch { }

        return Path.Combine(root, label);
    }

    public static SettingsModel Load(string dir)
    {
        var cfg = new SettingsModel();
        var path = PathFor(dir);

        // Файла настроек нет — это первый запуск на этом ПК.
        if (!File.Exists(path))
        {
            cfg.FirstRun = true;
            return cfg;
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
            if (node is null) return cfg;

            string S(string key, string fallback) => node[key]?.GetValue<string>() ?? fallback;
            int I(string key, int fallback) { try { return node[key]?.GetValue<int>() ?? fallback; } catch { return fallback; } }
            bool B(string key, bool fallback) { try { return node[key]?.GetValue<bool>() ?? fallback; } catch { return fallback; } }
            cfg.Port = I("port", cfg.Port);

            cfg.Enabled = B("enabled", cfg.Enabled);
            cfg.ChangeThreshold = I("change_threshold", cfg.ChangeThreshold);
            cfg.Tile = I("tile", cfg.Tile);
            cfg.DebounceMs = I("debounce_ms", cfg.DebounceMs);
            cfg.MinIntervalMs = I("min_interval_ms", cfg.MinIntervalMs);

            cfg.Format = S("format", cfg.Format);
            cfg.JpegQuality = I("jpeg_quality", cfg.JpegQuality);
            cfg.StorageLimitMb = I("storage_limit_mb", cfg.StorageLimitMb);

            cfg.MouseEnabled = B("mouse_enabled", cfg.MouseEnabled);
            cfg.MouseThresholdPx = I("mouse_threshold_px", cfg.MouseThresholdPx);
            cfg.MouseIntervalS = I("mouse_interval_s", cfg.MouseIntervalS);

            cfg.PauseOnBrowser = B("pause_on_browser", cfg.PauseOnBrowser);
            cfg.TrayIcon = B("tray_icon", cfg.TrayIcon);
            cfg.Autostart = B("autostart", cfg.Autostart);
            cfg.PcLabel = S("pc_label", cfg.PcLabel);
            cfg.ScreensDir = S("screens_dir", cfg.ScreensDir);

            // В старых конфигах поля нет — считаем, что программа уже работала.
            cfg.FirstRun = B("first_run", false);

            if (node["ignore_zones"] is JsonArray zones)
            {
                foreach (var item in zones)
                {
                    if (item is not JsonObject z) continue;
                    cfg.Zones.Add(new Zone
                    {
                        X = z["x"]?.GetValue<int>() ?? 0,
                        Y = z["y"]?.GetValue<int>() ?? 0,
                        W = z["w"]?.GetValue<int>() ?? 0,
                        H = z["h"]?.GetValue<int>() ?? 0,
                        On = z["on"]?.GetValue<bool>() ?? true,
                        Name = z["name"]?.GetValue<string>() ?? ""
                    });
                }
            }
        }
        catch { }

        return cfg;
    }

    public void Save(string dir)
    {
        var zones = new JsonArray();
        foreach (var z in Zones)
            zones.Add(new JsonObject
            {
                ["x"] = z.X,
                ["y"] = z.Y,
                ["w"] = z.W,
                ["h"] = z.H,
                ["on"] = z.On,
                ["name"] = z.Name
            });

        var node = new JsonObject
        {
            ["port"] = Port,
            ["enabled"] = Enabled,
            ["change_threshold"] = ChangeThreshold,
            ["tile"] = Tile,
            ["debounce_ms"] = DebounceMs,
            ["min_interval_ms"] = MinIntervalMs,
            ["format"] = Format,
            ["jpeg_quality"] = JpegQuality,
            ["storage_limit_mb"] = StorageLimitMb,
            ["mouse_enabled"] = MouseEnabled,
            ["mouse_threshold_px"] = MouseThresholdPx,
            ["mouse_interval_s"] = MouseIntervalS,
            ["pause_on_browser"] = PauseOnBrowser,
            ["tray_icon"] = TrayIcon,
            ["autostart"] = Autostart,
            ["pc_label"] = PcLabel,
            ["screens_dir"] = ScreensDir,
            ["first_run"] = FirstRun,
            ["ignore_zones"] = zones
        };

        // Ключи, которых не знаем, не теряем: прежде всего "version" — её пишет
        // публикация, и сборка берёт номер из неё. Иначе номер «отстаёт».
        try
        {
            var path = PathFor(dir);
            if (File.Exists(path) &&
                JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonObject old)
            {
                foreach (var pair in old)
                {
                    if (node.ContainsKey(pair.Key)) continue;
                    node[pair.Key] = pair.Value?.DeepClone();
                }
            }
        }
        catch { }

        File.WriteAllText(PathFor(dir), node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
    }
}
