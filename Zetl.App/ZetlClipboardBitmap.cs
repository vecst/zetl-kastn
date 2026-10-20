using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ZETL;

// Clipboard DIB/BMP conversion. The adapter owns clipboard handles; this
// helper owns only its temporary decoded bitmaps and managed byte arrays.
internal static class ZetlClipboardBitmap
{
    internal static byte[]? AddFileHeader(byte[] dib)
    {
        if (dib.Length < 40)
        {
            return null;
        }

        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(0, 4));
        var bitsPerPixel = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14, 2));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16, 4));
        var colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32, 4));
        if (headerSize < 40 || headerSize > dib.Length)
        {
            return null;
        }

        var paletteEntries = colorsUsed != 0
            ? colorsUsed
            : bitsPerPixel <= 8 ? 1u << bitsPerPixel : 0u;
        var masks = compression == 3 && headerSize == 40 ? 12 : 0;
        int pixelOffset;
        try
        {
            pixelOffset = checked(14 + headerSize + masks + (int)paletteEntries * 4);
        }
        catch (OverflowException)
        {
            return null;
        }
        if (pixelOffset > dib.Length + 14)
        {
            return null;
        }

        var bitmap = new byte[dib.Length + 14];
        bitmap[0] = (byte)'B';
        bitmap[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(2, 4), bitmap.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bitmap.AsSpan(10, 4), pixelOffset);
        dib.CopyTo(bitmap, 14);
        return bitmap;
    }

    internal static byte[] CreateDib(byte[] pngBytes)
    {
        using var source = SKBitmap.Decode(pngBytes)
            ?? throw new InvalidDataException("The PNG image could not be decoded.");
        var info = new SKImageInfo(
            source.Width,
            source.Height,
            SKColorType.Bgra8888,
            SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        if (!source.CopyTo(bitmap, SKColorType.Bgra8888))
        {
            throw new InvalidDataException("The PNG image could not be converted for the Windows clipboard.");
        }

        var rowBytes = checked(source.Width * 4);
        var pixelBytes = checked(rowBytes * source.Height);
        var dib = new byte[40 + pixelBytes];
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(0, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4, 4), source.Width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), -source.Height);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14, 2), 32);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20, 4), pixelBytes);
        for (var row = 0; row < source.Height; row++)
        {
            Marshal.Copy(
                bitmap.GetPixels() + row * bitmap.RowBytes,
                dib,
                40 + row * rowBytes,
                rowBytes);
        }

        return dib;
    }
}
