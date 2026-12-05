using System.Text.Json;
using Microsoft.Maui.Platform;
using Microsoft.Maui.Storage;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinWindow = Microsoft.UI.Xaml.Window;

namespace Lexql.App.Services;

public sealed record WindowLayout(int X, int Y, int Width, int Height, bool Maximized);

public static class WindowLayoutStore
{
    private static readonly string FilePath = Path.Combine(FileSystem.AppDataDirectory, "window.json");
    private static readonly object Gate = new();

    private static RectInt32 _normalBounds;
    private static bool _hasNormalBounds;
    private static Timer? _saveTimer;

    public static void Track(WinWindow native)
    {
        var appWindow = native.GetAppWindow();
        if (appWindow is null)
        {
            return;
        }

        Restore(appWindow);

        appWindow.Changed += (sender, args) =>
        {
            if (args.DidSizeChange || args.DidPositionChange)
            {
                ScheduleSave(sender);
            }
        };

        native.Closed += (_, _) => SaveNow(appWindow);
    }

    private static void Restore(AppWindow appWindow)
    {
        var layout = Load();
        if (layout is null)
        {
            return;
        }

        if (layout.Width > 200 && layout.Height > 100)
        {
            var bounds = ClampToDisplay(layout);
            appWindow.MoveAndResize(bounds);
            _normalBounds = bounds;
            _hasNormalBounds = true;
        }

        if (layout.Maximized && appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }
    }

    private static RectInt32 ClampToDisplay(WindowLayout layout)
    {
        var area = DisplayArea.GetFromPoint(new PointInt32(layout.X, layout.Y), DisplayAreaFallback.Nearest);
        var work = area?.WorkArea ?? new RectInt32(0, 0, 1280, 800);

        var width = Math.Min(layout.Width, work.Width);
        var height = Math.Min(layout.Height, work.Height);
        var x = Math.Clamp(layout.X, work.X, Math.Max(work.X, work.X + work.Width - width));
        var y = Math.Clamp(layout.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - height));

        return new RectInt32(x, y, width, height);
    }

    private static void ScheduleSave(AppWindow appWindow)
    {
        if (appWindow.Presenter is OverlappedPresenter
            {
                State: not OverlappedPresenterState.Maximized and not OverlappedPresenterState.Minimized
            })
        {
            _normalBounds = new RectInt32(
                appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);
            _hasNormalBounds = true;
        }

        lock (Gate)
        {
            _saveTimer ??= new Timer(_ => SaveNow(appWindow));
            _saveTimer.Change(500, Timeout.Infinite);
        }
    }

    private static void SaveNow(AppWindow appWindow)
    {
        try
        {
            var maximized = appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
            var bounds = _hasNormalBounds
                ? _normalBounds
                : new RectInt32(appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);

            Save(new WindowLayout(bounds.X, bounds.Y, bounds.Width, bounds.Height, maximized));
        }
        catch
        {
        }
    }

    private static WindowLayout? Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<WindowLayout>(File.ReadAllText(FilePath))
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static void Save(WindowLayout layout)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(layout));
        }
        catch
        {
        }
    }
}
