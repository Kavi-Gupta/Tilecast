using Windows.Foundation;

namespace Io.Nekohasekai.ScreenSharing.Session;

public readonly record struct VirtualDisplayMode(int Width, int Height, int Density)
{
    public const double MinimumLongSide = 800;
    public const double MinimumShortSide = 525;
    public static readonly Size MinimumWindowPoints = new(MinimumLongSide * 0.75, MinimumShortSide * 0.75);
    public const double MinimumScale = 1.0;
    public const double MaximumScale = 2.0;
    public const double ScaleStep = 0.25;

    public static IReadOnlyList<double> ResolutionScales { get; } =
        [1.0, 1.25, 1.5, 1.75, 2.0];

    public int PixelWidth => Width * Density;
    public int PixelHeight => Height * Density;

    public static double ClampScale(double scale)
    {
        var stepped = Math.Round(scale / ScaleStep) * ScaleStep;
        return Math.Clamp(stepped, MinimumScale, MaximumScale);
    }

    // ScreenSharing's -[SSSessionView setDynamicSize:] requests two pixels per point (ScreenSharing 776.27,
    // macOS 27.0.1 26A434, UUID EC0B2C20-F816-3FCE-822D-F9403C09EB50, -[SSSessionView setDynamicSize:]
    // 0x1cc0a3788..0x1cc0a37f0).
    public static VirtualDisplayMode? Matching(Size area, double screenScale, double resolutionScale)
    {
        if (area.Width < 1 || area.Height < 1)
        {
            return null;
        }
        var density = screenScale > 1.0 ? 2 : 1;
        var pointsW = area.Width * resolutionScale;
        var pointsH = area.Height * resolutionScale;
        var grow = Math.Max(
            1.0,
            Math.Max(
                MinimumLongSide / Math.Max(pointsW, pointsH),
                MinimumShortSide / Math.Min(pointsW, pointsH)));
        return new VirtualDisplayMode(
            Width: (int)Math.Floor((pointsW * grow) + 0.001),
            Height: (int)Math.Floor((pointsH * grow) + 0.001),
            Density: density);
    }

    public static int LargestSide(Size screen, double screenScale) =>
        Matching(screen, screenScale, MaximumScale) is { } mode
            ? Math.Max(mode.PixelWidth, mode.PixelHeight)
            : 0;

    // One display with the size of the local monitor. rootshell-vnc runs 2560x1440 points at two pixels per
    // point on macOS 27, with sizes in whole blocks of 16x8 pixels; anything larger gets one pixel per point.
    public static VirtualDisplayMode Fixed(Size screen, double screenScale, double resolutionScale, int widthMultiple)
    {
        const int largestWidth = 5120;
        const int largestHeight = 2880;
        var mode = Matching(screen, screenScale, resolutionScale) ?? new VirtualDisplayMode(1920, 1080, 2);
        if (Math.Max(mode.PixelWidth, mode.PixelHeight) > largestWidth || Math.Min(mode.PixelWidth, mode.PixelHeight) > largestHeight)
        {
            mode = mode with { Density = 1 };
        }
        var fit = Math.Min(
            1.0,
            Math.Min(
                (double)largestWidth / Math.Max(mode.PixelWidth, mode.PixelHeight),
                (double)largestHeight / Math.Min(mode.PixelWidth, mode.PixelHeight)));
        mode = mode with
        {
            Width = (int)(mode.Width * fit) / 16 * 16,
            Height = (int)(mode.Height * fit) / 8 * 8,
        };
        return mode.AlignedToWidthMultiple(widthMultiple);
    }

    // Apple's viewer asks for two displays of 1920x1080 points. A Mac refuses more than 3840x2160
    // pixels for each of them, so other shapes stay inside that.
    public static VirtualDisplayMode OneOfTwo(Size screen, int widthMultiple)
    {
        const int width = 1920;
        const int height = 1080;
        var mode = new VirtualDisplayMode(width, height, 2);
        if (screen.Width >= 1 && screen.Height >= 1)
        {
            var scale = Math.Min(width / screen.Width, height / screen.Height);
            mode = mode with
            {
                Width = Math.Max((int)MinimumLongSide, (int)Math.Round(screen.Width * scale)),
                Height = Math.Max((int)MinimumShortSide, (int)Math.Round(screen.Height * scale)),
            };
        }
        return mode.AlignedToWidthMultiple(widthMultiple);
    }

    public VirtualDisplayMode AlignedToWidthMultiple(int multiple)
    {
        var width = Width;
        while (width > 1 && (width * Density) % multiple != 0)
        {
            width--;
        }
        return this with { Width = width };
    }
}

public sealed class VirtualDisplayRequests
{
    private Action<VirtualDisplayMode>? _send;
    private int _widthMultiple = 1;
    private bool _sizedByConnection;
    private (int Width, int Height)? _framebufferSize;
    private VirtualDisplayMode? _sent;
    private bool _awaitsAnswer;

    public bool IsOpening { get; private set; }
    public Action? OnIdle { get; set; }
    public bool IsIdle => !_awaitsAnswer && !IsOpening;

    public void Reset(int widthMultiple = 1, bool sizedByConnection = false, Action<VirtualDisplayMode>? sender = null)
    {
        _send = sender;
        _widthMultiple = widthMultiple;
        _sizedByConnection = sizedByConnection;
        _framebufferSize = null;
        _sent = null;
        _awaitsAnswer = false;
        IsOpening = false;
    }

    public void Open()
    {
        IsOpening = true;
    }

    public void ConnectionDidOpen(bool offersVirtualDisplay)
    {
        if (!IsOpening)
        {
            return;
        }
        IsOpening = false;
        if (_sizedByConnection &&
            _sent is { } sent &&
            _framebufferSize == (sent.PixelWidth, sent.PixelHeight))
        {
            Answered();
        }
        else if (!offersVirtualDisplay)
        {
            _awaitsAnswer = false;
            _sent = null;
            ReportIdle();
        }
        else
        {
            ReportIdle();
        }
    }

    public void Request(VirtualDisplayMode requested)
    {
        var mode = requested.AlignedToWidthMultiple(_widthMultiple);
        if (mode == _sent || _send is null)
        {
            return;
        }
        _sent = mode;
        _awaitsAnswer = true;
        _send(mode);
    }

    public void FramebufferDidChange(int width, int height, bool resized)
    {
        var size = (width, height);
        var previous = _framebufferSize;
        if (resized)
        {
            _framebufferSize = size;
        }
        if (!_awaitsAnswer || _sent is not { } sent)
        {
            return;
        }
        if ((sent.PixelWidth == width && sent.PixelHeight == height) ||
            (resized && previous is not null && previous != size))
        {
            Answered();
        }
    }

    public void DisplaysDidChange(IReadOnlyList<RemoteDisplay> displays, int framebufferWidth, int framebufferHeight)
    {
        if (!_awaitsAnswer ||
            _sent is not { } sent ||
            sent.PixelWidth != framebufferWidth ||
            sent.PixelHeight != framebufferHeight ||
            !displays.Any(d => d.IsVirtual && d.Width == sent.Width && d.Height == sent.Height))
        {
            return;
        }
        Answered();
    }

    private void Answered()
    {
        _awaitsAnswer = false;
        ReportIdle();
    }

    private void ReportIdle()
    {
        if (IsIdle)
        {
            OnIdle?.Invoke();
        }
    }
}
