using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

// Shows the second of two remote displays. The session, its toolbar and its dialogs belong to the SessionWindow.
public sealed partial class SecondDisplayWindow : Window
{
    private const nuint SubclassId = 0x4F53_5332u;
    private const uint WmMove = 0x0003;
    private const uint WmSize = 0x0005;
    private const uint WmActivate = 0x0006;
    private const uint WmSetCursor = 0x0020;
    private const uint WmInputLangChange = 0x0051;
    private const uint WmDisplayChange = 0x007E;
    private const uint WmInput = 0x00FF;
    private const uint WmEnterSizeMove = 0x0231;
    private const uint WmExitSizeMove = 0x0232;
    private const uint WmDpiChanged = 0x02E0;
    private const nuint SizeMinimized = 1;
    private const double InitialWidth = 1280;
    private const double LargestShareOfMonitor = 0.8;

    private readonly SessionWindow _owner;
    private readonly nint _ownerHwnd;
    private readonly nint _hwnd;
    private readonly WinKeyTarget _keyTarget;
    private GCHandle _selfHandle;
    private RectInt32? _boundsBeforeFullScreen;
    private bool _capturesKeyboard;
    private bool _isClosed;

    public SecondDisplayWindow(SessionWindow owner, nint ownerHwnd)
    {
        _owner = owner;
        _ownerHwnd = ownerHwnd;
        Controller = owner.Controller;
        UpdateTitle();
        Controller.PropertyChanged += OnControllerPropertyChanged;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"));

        Screen = new RemoteScreenControl();
        var root = new Grid { FlowDirection = AppLanguage.FlowDirection };
        root.Children.Add(Screen);
        root.PreviewKeyDown += (_, e) =>
        {
            if (!_capturesKeyboard)
            {
                _owner.HandleUncapturedKey(e);
            }
        };
        Content = root;

        _hwnd = WindowNative.GetWindowHandle(this);
        _keyTarget = new WinKeyTarget(_hwnd, OnKeyEvent);
        Screen.Attach(
            Controller,
            _hwnd,
            isWindowActive: () => IsWindowActive,
            canCaptureInput: () => _owner.AcceptsInput,
            isWindowMaximized: () => _boundsBeforeFullScreen is not null || IsMaximized,
            part: 1);
        Screen.RequestWindowAspectResize += OnRequestWindowAspectResize;

        InstallHook();
        PlaceWindow();
        Closed += OnWindowClosed;
    }

    public SessionController Controller { get; }

    internal RemoteScreenControl Screen { get; }

    internal bool IsWindowActive { get; private set; }

    internal bool IsMinimized { get; private set; }

    private bool IsMaximized =>
        AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };

    // Fills a monitor that the first window does not use; with a single monitor this window stays as it is.
    internal void SetFullScreen(bool fullScreen)
    {
        if (_isClosed || fullScreen == _boundsBeforeFullScreen is not null)
        {
            return;
        }
        if (!fullScreen)
        {
            SessionWindow.MarkFullscreenWindow(_hwnd, false);
            WinKeyHook.SetFullScreen(_hwnd, false);
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            AppWindow.MoveAndResize(_boundsBeforeFullScreen!.Value);
            _boundsBeforeFullScreen = null;
        }
        else
        {
            if (OtherMonitor() is not { } monitor)
            {
                return;
            }
            if (AppWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored } overlapped)
            {
                overlapped.Restore();
            }
            var bounds = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
            _boundsBeforeFullScreen = bounds;
            AppWindow.Move(new PointInt32(monitor.WorkArea.X, monitor.WorkArea.Y));
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            WinKeyHook.SetFullScreen(_hwnd, true);
            SessionWindow.AssertFullScreenOverTaskbar(_hwnd);
        }
        Screen.HandleFullScreenChanged();
    }

    internal void UpdateKeyboardCapture()
    {
        var captures = IsWindowActive && !IsMinimized && !_isClosed && _owner.AcceptsInput && Controller.IsControlling;
        if (captures == _capturesKeyboard)
        {
            return;
        }
        _capturesKeyboard = captures;
        if (captures)
        {
            WinKeyHook.Capture(_keyTarget);
        }
        else
        {
            WinKeyHook.Release(_keyTarget);
        }
    }

    // The monitor this window is on, unless the first window is there too.
    private DisplayArea? OtherMonitor()
    {
        var taken = DisplayArea.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_ownerHwnd), DisplayAreaFallback.Nearest).DisplayId.Value;
        var current = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
        if (current.DisplayId.Value != taken)
        {
            return current;
        }
        // Enumerating DisplayArea.FindAll() with foreach fails in some Windows App SDK versions.
        var all = DisplayArea.FindAll();
        for (var i = 0; i < all.Count; i++)
        {
            if (all[i].DisplayId.Value != taken)
            {
                return all[i];
            }
        }
        return null;
    }

    private void PlaceWindow()
    {
        var work = (OtherMonitor() ?? DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)).WorkArea;
        // Moved first, so that the scale is that of the monitor it opens on.
        AppWindow.Move(new PointInt32(work.X, work.Y));
        var area = Screen.Area;
        ResizeStage(new Size(InitialWidth, InitialWidth * area.Height / area.Width), work, centers: true);
    }

    private void OnRequestWindowAspectResize(Size stage) =>
        ResizeStage(stage, DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea, centers: false);

    private void ResizeStage(Size stage, RectInt32 work, bool centers)
    {
        if (_isClosed || stage.Width <= 0 || stage.Height <= 0)
        {
            return;
        }
        var scale = this.DpiScale();
        var limit = centers ? LargestShareOfMonitor : 1.0;
        var chromeWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width;
        var chromeHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height;
        var fit = Math.Min(1.0, Math.Min(
            ((work.Width * limit) - chromeWidth) / (stage.Width * scale),
            ((work.Height * limit) - chromeHeight) / (stage.Height * scale)));
        var width = (int)Math.Round(stage.Width * scale * fit) + chromeWidth;
        var height = (int)Math.Round(stage.Height * scale * fit) + chromeHeight;
        var x = centers ? work.X + ((work.Width - width) / 2) : AppWindow.Position.X;
        var y = centers ? work.Y + ((work.Height - height) / 2) : AppWindow.Position.Y;
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void OnControllerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionController.IsPointerLocked))
        {
            UpdateTitle();
        }
    }

    // The hint for a locked mouse is drawn in the first window only.
    private void UpdateTitle()
    {
        var title = L.Tr("{0} – Display 2", Controller.Title);
        Title = Controller.IsPointerLocked && KeyShortcuts.Shared.PointerRelease is { IsEmpty: false } chord
            ? L.Tr("{0} – press {1} together and let go to free the mouse", title, chord.LocalDisplayName)
            : title;
    }

    private void OnKeyEvent(WinKeyEvent keyEvent)
    {
        if (!_isClosed)
        {
            Screen.TrackReleaseChord(keyEvent);
            _owner.HandleSessionKey(keyEvent);
        }
    }

    private void ApplyActivation(bool active)
    {
        if (_isClosed || IsWindowActive == active)
        {
            return;
        }
        IsWindowActive = active;
        UpdateKeyboardCapture();
        Screen.HandleWindowActivationChanged(active);
        if (active)
        {
            Controller.WindowActivated();
        }
        else
        {
            Controller.WindowDeactivated();
        }
    }

    private unsafe void InstallHook()
    {
        _selfHandle = GCHandle.Alloc(this);
        Win32.SetWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId, (nuint)GCHandle.ToIntPtr(_selfHandle));
    }

    private unsafe void UninstallHook()
    {
        Win32.RemoveWindowSubclass(_hwnd, &WindowSubclassProc, SubclassId);
        _selfHandle.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowSubclassProc(nint hWnd, uint message, nuint wParam, nint lParam, nuint subclassId, nuint refData)
    {
        if (GCHandle.FromIntPtr((nint)refData).Target is SecondDisplayWindow { _isClosed: false } window &&
            window.HandleMessage(message, wParam, lParam))
        {
            return 1;
        }
        return Win32.DefSubclassProc(hWnd, message, wParam, lParam);
    }

    private bool HandleMessage(uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case WmInput:
                Screen.HandleRawMouseInput(lParam);
                break;
            case WmSetCursor:
                return (lParam & 0xFFFF) == 1 && Screen.TryApplyWin32Cursor();
            case WmEnterSizeMove:
                Screen.NotifyLiveResizeStarted();
                break;
            case WmExitSizeMove:
                Screen.NotifyLiveResizeEnded();
                break;
            case WmActivate:
                ApplyActivation((wParam & 0xFFFF) != 0);
                break;
            case WmSize:
                var minimized = wParam == SizeMinimized;
                if (minimized != IsMinimized)
                {
                    IsMinimized = minimized;
                    UpdateKeyboardCapture();
                    Screen.SetOccluded(minimized);
                    _owner.UpdateVisibility();
                }
                break;
            case WmMove:
            case WmDisplayChange:
            case WmDpiChanged:
                Screen.NotifyWindowMovedOrMonitorChanged();
                break;
            case WmInputLangChange:
                Controller.LocalKeyboardLayoutDidChange();
                break;
        }
        return false;
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (IsWindowActive)
        {
            Controller.WindowDeactivated();
        }
        Controller.PropertyChanged -= OnControllerPropertyChanged;
        _isClosed = true;
        IsWindowActive = false;
        WinKeyHook.Release(_keyTarget);
        WinKeyHook.SetFullScreen(_hwnd, false);
        Screen.Dispose();
        UninstallHook();
    }
}
