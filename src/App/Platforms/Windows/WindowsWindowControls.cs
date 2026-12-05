using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using MauiApplication = Microsoft.Maui.Controls.Application;
using NativeWindow = Microsoft.UI.Xaml.Window;

namespace Lexql.App.Services;

public sealed class WindowsWindowControls : IWindowControls
{
    private const int VkLeftButton = 0x01;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private struct Point
    {
        public int X;
        public int Y;
    }

    private DispatcherQueueTimer? _dragTimer;
    private PointInt32 _dragOffset;

    public bool Supported => true;

    public void Minimize() => Presenter()?.Minimize();

    public void ToggleMaximize()
    {
        if (Presenter() is not { } presenter)
        {
            return;
        }

        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            presenter.Restore();
        }
        else
        {
            presenter.Maximize();
        }
    }

    public void Close() => Native()?.Close();

    public void BeginDrag()
    {
        if (Native() is not { } native || !GetCursorPos(out var cursor))
        {
            return;
        }

        var position = native.AppWindow.Position;
        _dragOffset = new PointInt32(position.X - cursor.X, position.Y - cursor.Y);

        _dragTimer ??= CreateDragTimer(native);
        _dragTimer.Start();
    }

    public void EndDrag() => _dragTimer?.Stop();

    private DispatcherQueueTimer CreateDragTimer(NativeWindow native)
    {
        var timer = native.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(8);
        timer.Tick += (_, _) => OnDragTick();
        return timer;
    }

    private void OnDragTick()
    {
        if ((GetAsyncKeyState(VkLeftButton) & 0x8000) == 0)
        {
            _dragTimer?.Stop();
            return;
        }

        if (Native() is { } native && GetCursorPos(out var cursor))
        {
            native.AppWindow.Move(new PointInt32(cursor.X + _dragOffset.X, cursor.Y + _dragOffset.Y));
        }
    }

    private static NativeWindow? Native()
    {
        var windows = MauiApplication.Current?.Windows;
        if (windows is null || windows.Count == 0)
        {
            return null;
        }

        return windows[0].Handler?.PlatformView as NativeWindow;
    }

    private static OverlappedPresenter? Presenter() => Native()?.AppWindow.Presenter as OverlappedPresenter;
}
