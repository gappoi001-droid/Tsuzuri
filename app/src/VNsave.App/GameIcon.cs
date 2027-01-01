using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VNsave.App;

// Size is what the icon was drawn at; a small one is shown small rather than blown up.
public sealed record GameIcon(BitmapSource Image, int Size, Oklch Color)
{
    public static GameIcon? Load(LocalGame game)
    {
        try
        {
            var image = GameDetector.FindIconFile(game.ExecutablePath, game.Definition.DisplayName) is { } file ? FromFile(file) : FromExecutable(game.ExecutablePath);
            if (image is null) return null;
            image = Detach(image);
            return new(image, image.PixelWidth, IconColor.Of(image));
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or COMException or InvalidOperationException or OverflowException) { return null; }
    }

    // A frame keeps its decoder, which belongs to the thread that made it. The pixels alone belong to none.
    private static BitmapSource Detach(BitmapSource image)
    {
        var plain = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        byte[] pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        var copy = BitmapSource.Create(plain.PixelWidth, plain.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, plain.PixelWidth * 4);
        copy.Freeze();
        return copy;
    }

    private static BitmapSource FromFile(string path)
    {
        using var stream = File.OpenRead(path);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames
            .OrderByDescending(f => f.PixelWidth).ThenByDescending(f => f.Format.BitsPerPixel).First();
    }

    private static BitmapSource? FromExecutable(string path)
    {
        int size = LargestSize(path);
        if (size == 0) return null;
        var handles = new IntPtr[1];
        if (PrivateExtractIcons(path, 0, size, size, handles, new uint[1], 1, 0) is 0 or uint.MaxValue || handles[0] == IntPtr.Zero) return null;
        try { return Imaging.CreateBitmapSourceFromHIcon(handles[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DestroyIcon(handles[0]); }
    }

    // Read from the first icon group, the one Explorer shows. 0 when the file has no icon.
    private static int LargestSize(string path)
    {
        const int groupIcon = 14, asDataOnly = 0x22;
        var module = LoadLibraryEx(path, IntPtr.Zero, asDataOnly);
        if (module == IntPtr.Zero) return 0;
        int best = 0;
        try
        {
            EnumResourceNames(module, groupIcon, (_, _, name, _) =>
            {
                var resource = FindResource(module, name, groupIcon);
                var data = LockResource(LoadResource(module, resource));
                uint length = SizeofResource(module, resource);
                if (data == IntPtr.Zero || length < 6) return false;
                int count = Math.Min(Marshal.ReadInt16(data, 4), ((int)length - 6) / 14);
                for (int i = 0; i < count; i++) best = Math.Max(best, Marshal.ReadByte(data, 6 + 14 * i) is var width && width == 0 ? 256 : width);
                return false;
            }, IntPtr.Zero);
        }
        finally { FreeLibrary(module); }
        return best;
    }

    private delegate bool EnumNames(IntPtr module, IntPtr type, IntPtr name, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint PrivateExtractIcons(string file, int index, int width, int height, IntPtr[] icons, uint[] ids, uint count, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll")] private static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32.dll", EntryPoint = "EnumResourceNamesW")] private static extern bool EnumResourceNames(IntPtr module, IntPtr type, EnumNames callback, IntPtr parameter);
    [DllImport("kernel32.dll", EntryPoint = "FindResourceW")] private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32.dll")] private static extern uint SizeofResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);
    [DllImport("kernel32.dll")] private static extern IntPtr LockResource(IntPtr resource);
}
