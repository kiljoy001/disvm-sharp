using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("DisVM.Tests")]

namespace DisVM.Gui;

internal static class AvaloniaPixel
{
    /// <summary>Write canonical 0xAARRGGBB pixels as premultiplied BGRA bytes.</summary>
    internal static unsafe void WriteBgraPremul(uint[] source, int width, int height, int rowBytes, IntPtr destination)
    {
        byte* p = (byte*)destination;
        for (int y = 0; y < height; y++)
        {
            byte* row = p + y * rowBytes;
            for (int x = 0; x < width; x++)
            {
                uint c = source[y * width + x];
                // Stryker disable once Bitwise : c is uint, so >> is already a logical shift
                byte a = (byte)(c >> 24), r = (byte)(c >> 16), g = (byte)(c >> 8), b = (byte)c;
                byte* q = row + x * 4;
                q[0] = (byte)(b * a / 255);
                q[1] = (byte)(g * a / 255);
                q[2] = (byte)(r * a / 255);
                q[3] = a;
            }
        }
    }
}
