using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace VNsave.App;

// The parts of the window that Windows draws or keeps: the title bar, and the place on the screen.
internal static class WindowFrame
{
    // window.txt: the position in screen pixels, the client size at 96 DPI.
    private const string Format = "client96";
    private sealed record Saved(int X, int Y, int Width, int Height, bool Maximized);

    // Windows 11 takes the colours; Windows 10 only the dark title bar.
    public static void Paint(Window window, Theme theme)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        foreach (var (attribute, value) in new[] { (20, theme.IsDark ? 1 : 0), (35, ColorRef(theme.Wall)), (36, ColorRef(theme.Muted)) })
        { int number = value; _ = DwmSetWindowAttribute(handle, attribute, ref number, sizeof(int)); }
    }
    private static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;

    // Call from the constructor; the place is applied when the window has a handle.
    public static void Restore(Window window, string root)
    {
        if (Read(root) is not { } saved) return;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            const uint noSize = 1, noZOrder = 4, noActivate = 16;
            SetWindowPos(handle, IntPtr.Zero, saved.X, saved.Y, 0, 0, noSize | noZOrder | noActivate);
            var (frame, scale) = Frame(handle);
            window.Width = Math.Max(window.MinWidth, saved.Width + frame.Width / scale);
            window.Height = Math.Max(window.MinHeight, saved.Height + frame.Height / scale);
            if (saved.Maximized) window.WindowState = WindowState.Maximized;
        };
    }

    public static void Save(Window window, string root)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (handle == IntPtr.Zero || !GetWindowPlacement(handle, ref placement)) return;
        var (frame, scale) = Frame(handle);
        var place = placement.Normal;
        try
        {
            File.WriteAllText(Path.Combine(root, "window.txt"), string.Create(CultureInfo.InvariantCulture,
                $"{place.Left},{place.Top},{Math.Round((place.Right - place.Left - frame.Width) / scale)},{Math.Round((place.Bottom - place.Top - frame.Height) / scale)},{(window.WindowState == WindowState.Maximized ? 1 : 0)},{Format}"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static Saved? Read(string root)
    {
        try
        {
            string[] parts = File.ReadAllText(Path.Combine(root, "window.txt")).Trim().Split(',');
            if (parts.Length < 6 || parts[5] != Format) return null;
            int[] numbers = parts.Take(4).Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            if (numbers[2] <= 0 || numbers[3] <= 0) return null;
            // A place on a screen that is gone would open the window out of reach.
            var corner = new Box { Left = numbers[0] + 40, Top = numbers[1] + 20, Right = numbers[0] + 160, Bottom = numbers[1] + 100 };
            return MonitorFromRect(ref corner, 0) == IntPtr.Zero ? null : new(numbers[0], numbers[1], numbers[2], numbers[3], parts[4] == "1");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or OverflowException) { return null; }
    }

    private static (Size Frame, double Scale) Frame(IntPtr handle)
    {
        uint dpi = GetDpiForWindow(handle);
        var box = new Box();
        AdjustWindowRectExForDpi(ref box, (uint)GetWindowLong(handle, -16), false, (uint)GetWindowLong(handle, -20), dpi);
        return (new(box.Right - box.Left, box.Bottom - box.Top), dpi / 96d);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public Box Normal; }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool AdjustWindowRectExForDpi(ref Box box, uint style, bool menu, uint extended, uint dpi);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Box box, uint flags);
}
