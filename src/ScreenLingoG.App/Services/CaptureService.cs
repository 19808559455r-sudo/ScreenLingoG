using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ScreenLingoG.App.Services;

public sealed class CaptureException : Exception
{
    public CaptureException(string message) : base(message)
    {
    }
}

public sealed record CapturedFrame(
    byte[] Bgr24,
    int Width,
    int Height,
    int ScreenX,
    int ScreenY,
    double DpiScale,
    IntPtr TargetHandle,
    string TargetTitle,
    string ProcessName)
{
    public OcrInputImage ToOcrImage() => new(Bgr24, Width, Height);
}

public sealed class ForegroundTracker : IDisposable
{
    private readonly object gate = new();
    private readonly System.Threading.Timer timer;
    private readonly uint ownProcessId = (uint)Environment.ProcessId;
    private CaptureTargetInfo? lastExternal;
    private bool disposed;

    public ForegroundTracker()
    {
        PollOnce();
        timer = new System.Threading.Timer(_ => PollOnce(), null, 300, 300);
    }

    public event EventHandler? TargetChanged;

    public CaptureTargetInfo? CurrentTarget
    {
        get { lock (gate) { return lastExternal; } }
    }

    public void PollOnce()
    {
        try
        {
            IntPtr foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return;
            }

            _ = NativeMethods.GetWindowThreadProcessId(foreground, out uint processId);
            if (processId == ownProcessId)
            {
                return;
            }

            if (!NativeMethods.IsWindow(foreground) || !NativeMethods.IsWindowVisible(foreground) || NativeMethods.IsIconic(foreground))
            {
                return;
            }

            bool changed;
            CaptureTargetInfo info;
            lock (gate)
            {
                if (lastExternal is not null && lastExternal.Handle == foreground)
                {
                    return;
                }

                info = BuildTargetInfo(foreground, processId);
                if (!info.IsValid)
                {
                    return;
                }

                lastExternal = info;
                changed = true;
            }

            if (changed)
            {
                TargetChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch
        {
            // Foreground polling is best-effort and must never crash the UI.
        }
    }

    /// <summary>
    /// Returns the last foreground external window, or safely picks the topmost visible external
    /// top-level window when the app was started while our own window was in front.
    /// </summary>
    public CaptureTargetInfo? EnsureValidTarget()
    {
        lock (gate)
        {
            if (lastExternal is not null &&
                NativeMethods.IsWindow(lastExternal.Handle) &&
                NativeMethods.IsWindowVisible(lastExternal.Handle) &&
                !NativeMethods.IsIconic(lastExternal.Handle))
            {
                return lastExternal;
            }
        }

        CaptureTargetInfo? fallback = FindTopVisibleExternalWindow();
        if (fallback is not null)
        {
            lock (gate)
            {
                lastExternal = fallback;
            }

            TargetChanged?.Invoke(this, EventArgs.Empty);
        }

        lock (gate)
        {
            return lastExternal;
        }
    }

    private CaptureTargetInfo? FindTopVisibleExternalWindow()
    {
        IntPtr selected = IntPtr.Zero;
        uint selectedProcess = 0;
        string[] ignoredClasses =
        [
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "Windows.UI.Core.CoreWindow", "ApplicationManager_ImmersiveShellWindow",
            "ScreenClippingHost", "XamlExplorerHostIslandWindow"
        ];

        NativeMethods.EnumWindowsProc callback = (hwnd, lParam) =>
        {
            if (selected != IntPtr.Zero)
            {
                return false;
            }

            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);
            if (processId == ownProcessId || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
            {
                return true;
            }

            long exStyle = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }

            var className = new System.Text.StringBuilder(128);
            _ = NativeMethods.GetClassName(hwnd, className, className.Capacity);
            if (ignoredClasses.Contains(className.ToString(), StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }

            CaptureTargetInfo info = BuildTargetInfo(hwnd, processId);
            if (!info.IsValid || string.IsNullOrWhiteSpace(info.Title) || info.Title == "未命名窗口")
            {
                return true;
            }

            selected = hwnd;
            selectedProcess = processId;
            return false;
        };

        _ = NativeMethods.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return selected == IntPtr.Zero ? null : BuildTargetInfo(selected, selectedProcess);
    }

    private static CaptureTargetInfo BuildTargetInfo(IntPtr hwnd, uint processId)
    {
        if (!NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT client) || client.Width <= 0 || client.Height <= 0)
        {
            return new CaptureTargetInfo(IntPtr.Zero, string.Empty, string.Empty, default);
        }

        var origin = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hwnd, ref origin))
        {
            return new CaptureTargetInfo(IntPtr.Zero, string.Empty, string.Empty, default);
        }

        string title = NativeMethods.GetWindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title))
        {
            var className = new System.Text.StringBuilder(128);
            _ = NativeMethods.GetClassName(hwnd, className, className.Capacity);
            title = className.ToString();
        }

        string processName = "未知进程";
        try
        {
            processName = Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
            // The process may have exited between GetForegroundWindow and this lookup.
        }

        return new CaptureTargetInfo(
            hwnd,
            string.IsNullOrWhiteSpace(title) ? "未命名窗口" : title,
            processName,
            new RectI(origin.X, origin.Y, client.Width, client.Height));
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        timer.Dispose();
    }
}

public sealed class CaptureService
{
    /// <summary>
    /// Invoked with true before a CopyFromScreen fallback and false afterwards so the caller can
    /// hide its own overlay. PrintWindow excludes overlapping windows; CopyFromScreen does not.
    /// </summary>
    public Action<bool>? OverlayCaptureGuard { get; set; }

    public CapturedFrame Capture(CaptureTargetInfo target, CaptureMode mode)
    {
        if (mode == CaptureMode.LocalFullScreen)
        {
            return CapturePrimaryScreen();
        }

        return CaptureWindowClient(target);
    }

    public CapturedFrame CapturePrimaryScreen()
    {
        Rectangle bounds = Forms.Screen.PrimaryScreen?.Bounds ?? Forms.SystemInformation.VirtualScreen;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new CaptureException("无法获取主显示器尺寸。");
        }

        try
        {
            using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            }

            byte[] bgr = ToBgr24(bitmap, bounds.Width, bounds.Height);
            double scale = Math.Max(1.0, NativeMethods.GetDpiForSystem() / 96.0);
            return new CapturedFrame(
                bgr,
                bounds.Width,
                bounds.Height,
                bounds.Left,
                bounds.Top,
                scale,
                IntPtr.Zero,
                "主显示器",
                "屏幕");
        }
        catch (Exception ex) when (ex is not CaptureException)
        {
            throw new CaptureException("屏幕捕获失败：" + ex.Message);
        }
    }

    public CapturedFrame CaptureWindowClient(CaptureTargetInfo target)
    {
        IntPtr hwnd = target.Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
        {
            throw new CaptureException("目标窗口已关闭，请重新选择窗口。");
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            throw new CaptureException("目标窗口已最小化，无法捕获。");
        }

        if (!NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT client) || client.Width <= 0 || client.Height <= 0)
        {
            throw new CaptureException("目标窗口没有可捕获的客户区。");
        }

        var origin = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hwnd, ref origin))
        {
            throw new CaptureException("无法定位目标窗口。");
        }

        int width = client.Width;
        int height = client.Height;

        try
        {
            byte[]? bgr = null;

            // Capture the whole window with PrintWindow (without PW_CLIENTONLY). Chromium and other
            // custom-chrome windows may fail or return an empty client area when only the client is
            // requested; falling back to a screen copy in that case can also capture ScreenLingoG's
            // own topmost overlay, feeding translations back into OCR. Full-window PrintWindow
            // excludes overlapping top-level windows, so crop the requested client area from it.
            if (NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT windowRect))
            {
                int windowWidth = windowRect.Right - windowRect.Left;
                int windowHeight = windowRect.Bottom - windowRect.Top;
                int cropX = origin.X - windowRect.Left;
                int cropY = origin.Y - windowRect.Top;
                if (windowWidth > 0 && windowHeight > 0 && cropX >= 0 && cropY >= 0 &&
                    cropX + width <= windowWidth && cropY + height <= windowHeight)
                {
                    using var windowBitmap = new Bitmap(windowWidth, windowHeight, PixelFormat.Format32bppArgb);
                    bool printed;
                    using (Graphics graphics = Graphics.FromImage(windowBitmap))
                    {
                        IntPtr hdc = graphics.GetHdc();
                        try
                        {
                            printed = NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                        }
                        finally
                        {
                            graphics.ReleaseHdc(hdc);
                        }
                    }

                    if (printed)
                    {
                        using var clientBitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                        using (Graphics graphics = Graphics.FromImage(clientBitmap))
                        {
                            graphics.DrawImage(
                                windowBitmap,
                                new Rectangle(0, 0, width, height),
                                new Rectangle(cropX, cropY, width, height),
                                GraphicsUnit.Pixel);
                        }

                        if (!IsMostlyBlack(clientBitmap))
                        {
                            bgr = ToBgr24(clientBitmap, width, height);
                        }
                    }
                }
            }

            if (bgr is null)
            {
                bool guard = OverlayCaptureGuard is not null;
                try
                {
                    if (guard)
                    {
                        OverlayCaptureGuard!(true);
                    }

                    using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        // Some hardware-accelerated windows do not implement PrintWindow. Fall back
                        // to a screen copy of the same client rectangle.
                        graphics.CopyFromScreen(origin.X, origin.Y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                    }

                    bgr = ToBgr24(bitmap, width, height);
                }
                finally
                {
                    if (guard)
                    {
                        OverlayCaptureGuard!(false);
                    }
                }
            }

            double scale = GetDpiScale(hwnd);
            string title = string.IsNullOrWhiteSpace(target.Title) ? NativeMethods.GetWindowTitle(hwnd) : target.Title;
            return new CapturedFrame(bgr, width, height, origin.X, origin.Y, scale, hwnd, title, target.ProcessName);
        }
        catch (Exception ex) when (ex is not CaptureException)
        {
            throw new CaptureException("窗口捕获失败：" + ex.Message);
        }
    }

    private static byte[] ToBgr24(Bitmap source, int width, int height)
    {
        using var converted = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(converted))
        {
            graphics.DrawImageUnscaled(source, 0, 0);
        }

        BitmapData data = converted.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            byte[] result = new byte[width * height * 3];
            int stride = Math.Abs(data.Stride);
            for (int y = 0; y < height; y++)
            {
                IntPtr row = data.Scan0 + y * data.Stride;
                System.Runtime.InteropServices.Marshal.Copy(row, result, y * width * 3, width * 3);
            }

            _ = stride;
            return result;
        }
        finally
        {
            converted.UnlockBits(data);
        }
    }

    private static bool IsMostlyBlack(Bitmap bitmap)
    {
        int stepX = Math.Max(1, bitmap.Width / 24);
        int stepY = Math.Max(1, bitmap.Height / 24);
        int total = 0;
        int black = 0;
        for (int y = 0; y < bitmap.Height; y += stepY)
        {
            for (int x = 0; x < bitmap.Width; x += stepX)
            {
                Color c = bitmap.GetPixel(x, y);
                total++;
                if (c.R < 4 && c.G < 4 && c.B < 4)
                {
                    black++;
                }
            }
        }

        return total > 0 && black >= total * 0.98;
    }

    private static double GetDpiScale(IntPtr hwnd)
    {
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            dpi = NativeMethods.GetDpiForSystem();
        }

        return Math.Max(1.0, dpi / 96.0);
    }
}
