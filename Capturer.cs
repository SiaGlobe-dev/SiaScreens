/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SiaScreens;

/// Снимки экрана так же, как в оригинальной Rust-версии:
/// сравниваем кадр плитками (tile×tile), считаем изменённые пиксели,
/// не считаем «зоны покоя», держим минимальный интервал и паузу ожидания.
public sealed class Capturer : IDisposable
{
    private readonly SettingsModel _cfg;

    private byte[]? _previous;
    private int _width;
    private int _height;

    private DateTime _lastSave = DateTime.MinValue;
    private DateTime _lastMouse = DateTime.MinValue;
    private Point _mouseAnchor;
    private int _shots;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    public Capturer(SettingsModel cfg) => _cfg = cfg;

    public int Shots => _shots;
    public string LastError { get; private set; } = "";
    public long LastChangedPixels { get; private set; }

    public bool BrowserInForeground()
    {
        if (!_cfg.PauseOnBrowser) return false;
        try
        {
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out var pid);
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            var name = p.ProcessName.ToLowerInvariant();
            return name is "chrome" or "msedge" or "firefox" or "opera" or "browser" or "yandex" or "brave";
        }
        catch { return false; }
    }

    /// Один проход: force — снять сразу, иначе только при изменениях или движении мыши.
    public string? Capture(string appDir, bool force = false)
    {
        try
        {
            if (!force && BrowserInForeground()) return null;

            var frame = Grab(out var width, out var height);
            if (frame is null) return null;

            var changedPixels = 0L;
            var changed = false;

            if (_previous is not null && _previous.Length == frame.Length && _width == width && _height == height)
            {
                changedPixels = DiffTiles(_previous, frame, width, height, _cfg.Tile, _cfg.Zones);
                changed = changedPixels >= Math.Max(1, _cfg.ChangeThreshold);
            }
            else
            {
                changed = true; // первый кадр — считаем изменением
            }

            var mouse = false;
            if (!changed && _cfg.MouseEnabled && MouseMoved())
                mouse = true;

            if (!force && !changed && !mouse)
            {
                _previous = frame;
                _width = width;
                _height = height;
                return null;
            }

            if (!force && (DateTime.Now - _lastSave).TotalMilliseconds < Math.Max(300, _cfg.MinIntervalMs))
            {
                _previous = frame;
                _width = width;
                _height = height;
                return null;
            }

            // Пауза ожидания: даём картинке «устояться» и снимаем финальный кадр.
            if (!force && _cfg.DebounceMs > 0)
            {
                System.Threading.Thread.Sleep(Math.Clamp(_cfg.DebounceMs, 0, 5000));
                var settled = Grab(out width, out height);
                if (settled is not null) frame = settled;
            }

            var file = Save(frame, width, height, appDir);

            _previous = frame;
            _width = width;
            _height = height;
            _lastSave = DateTime.Now;
            if (mouse) _lastMouse = DateTime.Now;

            _shots++;
            LastChangedPixels = changedPixels;
            LastError = "";
            Cleanup(appDir);
            return file;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            return null;
        }
    }

    /// Кадр экрана в память: BGRA, 4 байта на пиксель.
    private static byte[]? Grab(out int width, out int height)
    {
        width = Math.Max(GetSystemMetrics(78), 1);
        height = Math.Max(GetSystemMetrics(79), 1);
        var left = GetSystemMetrics(76);
        var top = GetSystemMetrics(77);

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(left, top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);

        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var bytes = new byte[data.Stride * height];
            Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// Снимок всего экрана как картинка — для визуального выбора зон покоя.
    public static Bitmap? Snapshot()
    {
        try
        {
            var width = Math.Max(GetSystemMetrics(78), 1);
            var height = Math.Max(GetSystemMetrics(79), 1);
            var left = GetSystemMetrics(76);
            var top = GetSystemMetrics(77);

            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(left, top, 0, 0, bitmap.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch { return null; }
    }

    /// Сравнение плитками: сколько пикселей изменилось, «зоны покоя» не считаем.
    private static long DiffTiles(byte[] prev, byte[] cur, int width, int height, int tileSize, List<Zone> zones)
    {
        var tile = Math.Clamp(tileSize, 4, 256);
        var stride = width * 4;
        long changedPixels = 0;

        var active = zones.Where(z => z.On && z.W > 0 && z.H > 0).ToList();

        for (var ty = 0; ty < height; ty += tile)
        {
            for (var tx = 0; tx < width; tx += tile)
            {
                var x1 = Math.Min(tx + tile, width);
                var y1 = Math.Min(ty + tile, height);

                var inZone = active.Any(z => tx < z.X + z.W && x1 > z.X && ty < z.Y + z.H && y1 > z.Y);
                if (inZone) continue;

                var changed = false;
                for (var y = ty; y < y1 && !changed; y++)
                {
                    var row = y * stride;
                    var from = row + tx * 4;
                    var to = row + x1 * 4;
                    for (var i = from; i < to; i++)
                    {
                        if (prev[i] != cur[i]) { changed = true; break; }
                    }
                }

                if (changed) changedPixels += (long)(x1 - tx) * (y1 - ty);
            }
        }

        return changedPixels;
    }

    private bool MouseMoved()
    {
        if (!GetCursorPos(out var point)) return false;

        if (_mouseAnchor.X == 0 && _mouseAnchor.Y == 0)
        {
            _mouseAnchor = point;
            return false;
        }

        var moved = Math.Abs(point.X - _mouseAnchor.X) + Math.Abs(point.Y - _mouseAnchor.Y);
        if (moved < Math.Max(1, _cfg.MouseThresholdPx)) return false;
        if ((DateTime.Now - _lastMouse).TotalSeconds < Math.Max(1, _cfg.MouseIntervalS)) return false;

        _mouseAnchor = point;
        return true;
    }

    /// Сохранить кадр: JPEG с качеством или PNG без потерь. Имя — ЧЧ-ММ-СС, при совпадении -1, -2…
    private string Save(byte[] bgra, int width, int height, string appDir)
    {
        var dir = _cfg.TargetDir(appDir);
        Directory.CreateDirectory(dir);

        var isPng = _cfg.Format.Equals("png", StringComparison.OrdinalIgnoreCase);
        var ext = isPng ? "png" : "jpg";
        var baseName = DateTime.Now.ToString("HH-mm-ss");
        var name = baseName + "." + ext;
        var n = 1;
        while (File.Exists(Path.Combine(dir, name)))
            name = $"{baseName}-{n++}.{ext}";

        var path = Path.Combine(dir, name);

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(bgra, 0, data.Scan0, Math.Min(bgra.Length, data.Stride * height));
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        if (isPng)
        {
            bitmap.Save(path, ImageFormat.Png);
            return path;
        }

        var encoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
        if (encoder is null)
        {
            bitmap.Save(path, ImageFormat.Jpeg);
            return path;
        }

        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,
            (long)Math.Clamp(_cfg.JpegQuality, 30, 100));
        bitmap.Save(path, encoder, parameters);

        return path;
    }

    /// Лимит места: самые старые снимки удаляем.
    private void Cleanup(string appDir)
    {
        try
        {
            var root = _cfg.RootDir(appDir);
            if (!Directory.Exists(root)) return;

            var files = new DirectoryInfo(root)
                .GetFiles("*.*", SearchOption.AllDirectories)
                .Where(f => f.Extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                            f.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            long limit = (long)Math.Max(50, _cfg.StorageLimitMb) * 1024 * 1024;
            long total = 0;
            foreach (var file in files)
            {
                total += file.Length;
                if (total <= limit) continue;
                try { file.Delete(); } catch { }
            }
        }
        catch { }
    }

    public void Dispose()
    {
        _previous = null;
    }
}
