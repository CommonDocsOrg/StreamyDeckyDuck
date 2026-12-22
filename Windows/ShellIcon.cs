using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace StreamyDeckyDuck.Windows;

/// <summary>Reads the icon Explorer shows for a file, folder, shortcut or installed app.</summary>
internal static class ShellIcon
{
    public static Bitmap Read(string path, int size)
    {
        var interfaceId = typeof(IShellItemImageFactory).GUID;
        SHCreateItemFromParsingName(path, 0, in interfaceId, out var factory);
        const int iconOnly = 4;
        factory.GetImage(new Size32 { Width = size, Height = size }, iconOnly, out var handle);
        try
        {
            return CopyWithTransparency(handle);
        }
        finally
        {
            DeleteObject(handle);
            Marshal.ReleaseComObject(factory);
        }
    }

    // Image.FromHbitmap would drop the transparency.
    private static Bitmap CopyWithTransparency(nint handle)
    {
        int width, height;
        using (var plain = Image.FromHbitmap(handle))
        {
            (width, height) = (plain.Width, plain.Height);
        }

        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = width,
            Height = -height, // rows from the top
            Planes = 1,
            BitCount = 32,
        };
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        var screen = GetDC(0);
        var rows = GetDIBits(screen, handle, 0, (uint)height, data.Scan0, ref header, 0);
        _ = ReleaseDC(0, screen);
        bitmap.UnlockBits(data);
        if (rows == 0)
        {
            bitmap.Dispose();
            throw new IOException("Windows returned no picture");
        }

        return bitmap;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        void GetImage(Size32 size, int flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size32
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ColoursUsed, ColoursImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, nint context, in Guid interfaceId, out IShellItemImageFactory item);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, nint bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
}
