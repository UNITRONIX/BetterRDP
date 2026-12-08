using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BetterRDP.HostApp.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using WinRT.Interop;

namespace BetterRDP.HostApp;

public sealed partial class SplashWindow : Window
{
    private const int ContentWidthDip = 620;
    private const int ContentHeightDip = 340;
    private const int BlurBleedDip = 80;
    private const float BlurAmount = 32f;

    // Wydłużamy wstępną animację, żeby łatwiej było ocenić efekt rozmycia/ostrości.
    private static readonly TimeSpan RevealDuration = TimeSpan.FromMilliseconds(1600);
    private static readonly TimeSpan HoldAfterReveal = TimeSpan.FromMilliseconds(1000);

    private AppWindow? _appWindow;
    private bool _started;
    private DispatcherTimer? _timer;
    private DateTimeOffset _animStart;
    private LayeredBitmapWindow? _blurLayer;
    private LayeredBitmapWindow? _sharpLayer;

    public event EventHandler? Completed;

    public SplashWindow()
    {
        InitializeComponent();
        SystemBackdrop = null;
        ExtendsContentIntoTitleBar = true;
        BindVersionInfo();
        ConfigureChrome();
        Root.Loaded += OnRootLoaded;
        Activated += OnActivatedOnce;
    }

    private void BindVersionInfo()
    {
        var asm = Assembly.GetExecutingAssembly();
        var informational = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var fileVersion = asm.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;
        var assemblyVersion = asm.GetName().Version;

        var version = informational ?? fileVersion ?? assemblyVersion?.ToString(3) ?? "0.1.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        var displayVersion = plus >= 0 ? version[..plus] : version;
        var buildMeta = plus >= 0 ? version[(plus + 1)..] : null;

        VersionText.Text = L.Format("splash.version", ("version", displayVersion));
        BuildText.Text = L.Format(
            "splash.build",
            ("build", !string.IsNullOrWhiteSpace(buildMeta)
                ? buildMeta
                : fileVersion ?? assemblyVersion?.ToString() ?? displayVersion));
    }

    private void OnActivatedOnce(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        Activated -= OnActivatedOnce;
        WindowActivation.BringToFront(this, alwaysOnTop: true);
    }

    private void ConfigureChrome()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }

        ApplyBorderlessStyle(hwnd);
        MakeHostInvisible(hwnd);
        ResizeAndCenter(ContentWidthDip, ContentHeightDip);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BetterRDP.ico");
        if (File.Exists(iconPath))
        {
            _appWindow.SetIcon(iconPath);
        }
    }

    private static void ApplyBorderlessStyle(IntPtr hwnd)
    {
        var style = GetWindowLong(hwnd, GwlStyle);
        style &= ~(WsCaption | WsThickFrame | WsSystemMenu | WsMinimizeBox | WsMaximizeBox);
        _ = SetWindowLong(hwnd, GwlStyle, style);

        var backdropType = DwmSbtNone;
        _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropType, sizeof(int));

        var corner = DwmWcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

        var borderColor = DwmwaColorNone;
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(uint));
    }

    private static void MakeHostInvisible(IntPtr hwnd)
    {
        var ex = GetWindowLong(hwnd, GwlExStyle);
        _ = SetWindowLong(hwnd, GwlExStyle, ex | WsExLayered);
        _ = SetLayeredWindowAttributes(hwnd, 0, 0, LwaAlpha);
    }

    private static void MakeHostOpaque(IntPtr hwnd)
    {
        _ = SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha);
        var ex = GetWindowLong(hwnd, GwlExStyle);
        _ = SetWindowLong(hwnd, GwlExStyle, ex & ~WsExLayered);
    }

    private void ResizeAndCenter(int widthDip, int heightDip)
    {
        if (_appWindow is null)
        {
            return;
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        if (dpi < 96)
        {
            dpi = 96;
        }

        var scale = dpi / 96.0;
        var size = new SizeInt32((int)Math.Ceiling(widthDip * scale), (int)Math.Ceiling(heightDip * scale));
        _appWindow.Resize(size);

        var display = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
        var work = display.WorkArea;
        _appWindow.Move(new PointInt32(
            work.X + (work.Width - size.Width) / 2,
            work.Y + (work.Height - size.Height) / 2));
    }

    public void ShowForeground() => WindowActivation.BringToFront(this, alwaysOnTop: true);

    private async void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= OnRootLoaded;
        if (_started)
        {
            return;
        }

        _started = true;
        StatusText.Text = L.Get("splash.loading");
        await PrepareLayeredRevealAsync();
        StartRevealAnimation();
    }

    private async Task PrepareLayeredRevealAsync()
    {
        SplashCard.UpdateLayout();
        await Task.Delay(48);

        try
        {
            var rtb = new RenderTargetBitmap();
            await rtb.RenderAsync(SplashCard);
            var pixelWidth = rtb.PixelWidth;
            var pixelHeight = rtb.PixelHeight;
            if (pixelWidth <= 0 || pixelHeight <= 0)
            {
                ShowLiveSplash();
                return;
            }

            var pixels = await rtb.GetPixelsAsync();
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = GetDpiForWindow(hwnd);
            if (dpi < 96)
            {
                dpi = 96;
            }

            var scale = dpi / 96.0;
            var bleedPx = (int)Math.Ceiling(BlurBleedDip * scale);

            using var captured = SoftwareBitmap.CreateCopyFromBuffer(
                pixels,
                BitmapPixelFormat.Bgra8,
                pixelWidth,
                pixelHeight,
                BitmapAlphaMode.Premultiplied);

            using var device = CanvasDevice.GetSharedDevice();
            using var source = CanvasBitmap.CreateFromSoftwareBitmap(device, captured);

            var blurBytes = RenderPadded(device, source, bleedPx, blur: true);
            var sharpBytes = RenderPadded(device, source, bleedPx, blur: false);

            GetWindowRect(hwnd, out var cardRect);
            var origin = new PointInt32(cardRect.Left - bleedPx, cardRect.Top - bleedPx);
            var layerSize = new SizeInt32(pixelWidth + (bleedPx * 2), pixelHeight + (bleedPx * 2));

            _blurLayer = LayeredBitmapWindow.Show(blurBytes, layerSize, origin, 255);
            _sharpLayer = LayeredBitmapWindow.Show(sharpBytes, layerSize, origin, 0);

            _appWindow?.Hide();
        }
        catch
        {
            ShowLiveSplash();
        }
    }

    private static byte[] RenderPadded(CanvasDevice device, CanvasBitmap source, int bleedPx, bool blur)
    {
        var outW = (int)source.SizeInPixels.Width + (bleedPx * 2);
        var outH = (int)source.SizeInPixels.Height + (bleedPx * 2);

        // Width/height are DIPs at the given DPI. Pass dpi=96 so outW/outH map 1:1 to pixels
        // (otherwise a 125%/150% display inflates SizeInPixels and corrupts the layered DIB).
        using var target = new CanvasRenderTarget(device, outW, outH, 96f);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Windows.UI.Color.FromArgb(0, 0, 0, 0));
            if (blur)
            {
                ds.DrawImage(
                    new GaussianBlurEffect
                    {
                        Source = source,
                        BlurAmount = BlurAmount,
                        BorderMode = EffectBorderMode.Soft
                    },
                    bleedPx,
                    bleedPx);
            }
            else
            {
                ds.DrawImage(source, bleedPx, bleedPx);
            }
        }

        var pixelW = (int)target.SizeInPixels.Width;
        var pixelH = (int)target.SizeInPixels.Height;
        var raw = target.GetPixelBytes();
        var packed = PackBgraRows(raw, pixelW, pixelH);
        PremultiplyBgraIfNeeded(packed);
        return packed;
    }

    private static byte[] PackBgraRows(byte[] raw, int width, int height)
    {
        var expectedLen = width * height * 4;
        if (raw.Length == expectedLen)
        {
            return raw;
        }

        var packed = new byte[expectedLen];
        if (height <= 0)
        {
            return packed;
        }

        if (raw.Length % height == 0)
        {
            var rowStride = raw.Length / height;
            var rowBytes = width * 4;
            var copyLen = Math.Min(rowBytes, rowStride);
            for (var y = 0; y < height; y++)
            {
                Buffer.BlockCopy(raw, y * rowStride, packed, y * rowBytes, copyLen);
            }

            return packed;
        }

        Buffer.BlockCopy(raw, 0, packed, 0, Math.Min(raw.Length, expectedLen));
        return packed;
    }

    private static void PremultiplyBgraIfNeeded(byte[] bgra)
    {
        // UpdateLayeredWindow + AC_SRC_ALPHA expects premultiplied RGB.
        // Detect straight alpha (any channel > A) and convert only then.
        var needsPremultiply = false;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            if (a is > 0 and < 255 && (bgra[i] > a || bgra[i + 1] > a || bgra[i + 2] > a))
            {
                needsPremultiply = true;
                break;
            }
        }

        if (!needsPremultiply)
        {
            return;
        }

        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            bgra[i] = (byte)(bgra[i] * a / 255);
            bgra[i + 1] = (byte)(bgra[i + 1] * a / 255);
            bgra[i + 2] = (byte)(bgra[i + 2] * a / 255);
        }
    }

    private void ShowLiveSplash()
    {
        Root.Opacity = 1;
        MakeHostOpaque(WindowNative.GetWindowHandle(this));
        _appWindow?.Show();
        WindowActivation.BringToFront(this, alwaysOnTop: true);
        DisposeLayers();
    }

    private void StartRevealAnimation()
    {
        if (_blurLayer is null)
        {
            StatusText.Text = L.Get("splash.loading");
            return;
        }

        _animStart = DateTimeOffset.UtcNow;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += OnAnimTick;
        _timer.Start();
    }

    private async void OnAnimTick(object? sender, object e)
    {
        var elapsed = DateTimeOffset.UtcNow - _animStart;
        var t = Math.Clamp(elapsed.TotalMilliseconds / RevealDuration.TotalMilliseconds, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3);
        _sharpLayer?.SetOpacity((byte)Math.Clamp((int)Math.Round(eased * 255), 0, 255));
        _blurLayer?.SetOpacity((byte)Math.Clamp((int)Math.Round((1 - eased) * 255), 0, 255));

        if (t < 1)
        {
            return;
        }

        _timer?.Stop();
        _timer = null;
        _sharpLayer?.SetOpacity(255);
        _blurLayer?.SetOpacity(0);
        ShowLiveSplash();
        StatusText.Text = L.Get("splash.ready");

        await Task.Delay(HoldAfterReveal);
        FinishSplash();
    }

    private void FinishSplash()
    {
        _timer?.Stop();
        _timer = null;
        Completed?.Invoke(this, EventArgs.Empty);
    }

    public void CloseSplash()
    {
        _timer?.Stop();
        _timer = null;
        DisposeLayers();
        Close();
    }

    private void DisposeLayers()
    {
        _blurLayer?.Dispose();
        _sharpLayer?.Dispose();
        _blurLayer = null;
        _sharpLayer = null;
    }

    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const int LwaAlpha = 0x00000002;
    private const int WsCaption = 0x00C00000;
    private const int WsThickFrame = 0x00040000;
    private const int WsSystemMenu = 0x00080000;
    private const int WsMinimizeBox = 0x00020000;
    private const int WsMaximizeBox = 0x00010000;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmWcpRound = 2;
    private const int DwmSbtNone = 1;
    private const uint DwmwaColorNone = 0xFFFFFFFE;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private sealed class LayeredBitmapWindow : IDisposable
    {
        private static readonly WndProcKeepAlive ProcKeepAlive = HaloWndProc;
        private static bool _classRegistered;

        private readonly IntPtr _hwnd;
        private readonly IntPtr _screenDc;
        private readonly IntPtr _memDc;
        private readonly IntPtr _dib;
        private readonly SizeInt32 _size;
        private readonly PointInt32 _origin;
        private bool _disposed;

        private LayeredBitmapWindow(IntPtr hwnd, IntPtr screenDc, IntPtr memDc, IntPtr dib, SizeInt32 size, PointInt32 origin)
        {
            _hwnd = hwnd;
            _screenDc = screenDc;
            _memDc = memDc;
            _dib = dib;
            _size = size;
            _origin = origin;
        }

        public static LayeredBitmapWindow Show(byte[] bgra, SizeInt32 size, PointInt32 origin, byte opacity)
        {
            EnsureClass();
            var hwnd = CreateWindowEx(
                WsExLayered | WsExToolwindow | WsExTopmost | WsExNoActivate,
                LayerClassName,
                string.Empty,
                WsPopup,
                origin.X,
                origin.Y,
                size.Width,
                size.Height,
                IntPtr.Zero,
                IntPtr.Zero,
                GetModuleHandle(null),
                IntPtr.Zero);

            var screenDc = GetDC(IntPtr.Zero);
            var memDc = CreateCompatibleDC(screenDc);
            var bmi = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = size.Width,
                    Height = -size.Height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };

            var dib = CreateDIBSection(memDc, ref bmi, 0, out var bits, IntPtr.Zero, 0);
            if (hwnd == IntPtr.Zero || dib == IntPtr.Zero || bits == IntPtr.Zero)
            {
                throw new InvalidOperationException("Could not create layered splash surface.");
            }

            var expectedLen = size.Width * size.Height * 4;
            if (bgra.Length != expectedLen)
            {
                // Safety net: never leave uninitialized bytes in the DIB.
                var tmp = new byte[expectedLen];
                Buffer.BlockCopy(bgra, 0, tmp, 0, Math.Min(bgra.Length, expectedLen));
                bgra = tmp;
            }

            Marshal.Copy(bgra, 0, bits, expectedLen);
            _ = SelectObject(memDc, dib);

            var window = new LayeredBitmapWindow(hwnd, screenDc, memDc, dib, size, origin);
            window.SetOpacity(opacity);
            ShowWindow(hwnd, SwShowNoActivate);
            return window;
        }

        public void SetOpacity(byte opacity)
        {
            var blend = new BlendFunction
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = opacity,
                AlphaFormat = AcSrcAlpha
            };
            var dst = new PointInt32(_origin.X, _origin.Y);
            var src = new PointInt32(0, 0);
            var size = new SizeInt32(_size.Width, _size.Height);
            _ = UpdateLayeredWindow(_hwnd, _screenDc, ref dst, ref size, _memDc, ref src, 0, ref blend, UlwAlpha);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
            }

            if (_dib != IntPtr.Zero)
            {
                DeleteObject(_dib);
            }

            if (_memDc != IntPtr.Zero)
            {
                DeleteDC(_memDc);
            }

            if (_screenDc != IntPtr.Zero)
            {
                _ = ReleaseDC(IntPtr.Zero, _screenDc);
            }
        }

        private static void EnsureClass()
        {
            if (_classRegistered)
            {
                return;
            }

            var wnd = new WndClassEx
            {
                Size = (uint)Marshal.SizeOf<WndClassEx>(),
                WndProc = ProcKeepAlive,
                Instance = GetModuleHandle(null),
                ClassName = LayerClassName,
                Background = IntPtr.Zero
            };
            if (RegisterClassEx(ref wnd) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // already exists
                {
                    throw new InvalidOperationException($"RegisterClassEx failed ({error}).");
                }
            }

            _classRegistered = true;
        }

        private static IntPtr HaloWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == 0x0010) // WM_CLOSE
            {
                DestroyWindow(hWnd);
                return IntPtr.Zero;
            }

            return DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private const string LayerClassName = "BetterRDPSplashLayer";
        private const int WsExLayered = 0x00080000;
        private const int WsExToolwindow = 0x00000080;
        private const int WsExTopmost = 0x00000008;
        private const int WsExNoActivate = 0x08000000;
        private const uint WsPopup = 0x80000000;
        private const int SwShowNoActivate = 4;
        private const byte AcSrcAlpha = 1;
        private const uint UlwAlpha = 2;

        private delegate IntPtr WndProcKeepAlive(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct BlendFunction
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public uint Size;
            public int Width;
            public int Height;
            public ushort Planes;
            public ushort BitCount;
            public uint Compression;
            public uint SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public uint ClrUsed;
            public uint ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public BitmapInfoHeader Header;
            public uint Colors;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WndClassEx
        {
            public uint Size;
            public uint Style;
            public WndProcKeepAlive WndProc;
            public int ClsExtra;
            public int WndExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            public string? MenuName;
            public string ClassName;
            public IntPtr IconSm;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowEx(
            int dwExStyle,
            string lpClassName,
            string lpWindowName,
            uint dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(
            IntPtr hwnd,
            IntPtr hdcDst,
            ref PointInt32 pptDst,
            ref SizeInt32 psize,
            IntPtr hdcSrc,
            ref PointInt32 pptSrc,
            uint crKey,
            ref BlendFunction pblend,
            uint dwFlags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr ho);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(
            IntPtr hdc,
            ref BitmapInfo pbmi,
            uint usage,
            out IntPtr ppvBits,
            IntPtr hSection,
            uint offset);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}
