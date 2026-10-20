extern alias ZetlApp;

using System.Buffers.Binary;
using SkiaSharp;
using Xunit;
using ZetlClipboardBitmap = ZetlApp::ZETL.ZetlClipboardBitmap;

namespace ZETL.Tests;

public sealed class ZetlClipboardBitmapTests
{
    [Theory]
    [InlineData(40, 24, 0, 0, 54)]
    [InlineData(40, 1, 0, 0, 62)]
    [InlineData(40, 4, 0, 0, 118)]
    [InlineData(40, 8, 0, 0, 1078)]
    [InlineData(40, 8, 0, 3, 66)]
    [InlineData(40, 16, 3, 0, 66)]
    [InlineData(52, 16, 3, 0, 66)]
    [InlineData(56, 32, 3, 0, 70)]
    [InlineData(108, 32, 3, 0, 122)]
    [InlineData(124, 32, 3, 0, 138)]
    public void BmpEnvelopeAccountsForHeadersPalettesAndBitfieldMasks(
        int headerSize, int bpp, int compression, uint colors, int expectedOffset)
    {
        var dib = Dib(headerSize, bpp, compression, colors, expectedOffset - 14 + 4);
        var original = dib.ToArray();
        var bmp = ZetlClipboardBitmap.AddFileHeader(dib);
        Assert.NotNull(bmp);
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal((byte)'M', bmp[1]);
        Assert.Equal(dib.Length + 14, Int32(bmp, 2));
        Assert.Equal(0, Int32(bmp, 6));
        Assert.Equal(expectedOffset, Int32(bmp, 10));
        Assert.Equal(dib, bmp[14..]);
        Assert.Equal(original, dib);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    [InlineData(39)]
    public void TruncatedHeadersAreRejected(int length) =>
        Assert.Null(ZetlClipboardBitmap.AddFileHeader(new byte[length]));

    [Theory]
    [InlineData(12, 24, 0, 0)]
    [InlineData(-1, 24, 0, 0)]
    [InlineData(124, 32, 0, 0)]
    [InlineData(40, 8, 0, 0)]
    [InlineData(40, 16, 3, 0)]
    [InlineData(40, 32, 0, uint.MaxValue)]
    [InlineData(40, 32, 0, 536870912)]
    public void ImpossibleHeaderPaletteAndMaskRangesAreRejected(int headerSize, int bpp, int compression, uint colors)
    {
        var dib = Dib(headerSize, bpp, compression, colors, 44);
        Assert.Null(ZetlClipboardBitmap.AddFileHeader(dib));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void BmpEnvelopeRetainsSignedHeightAndOpaquePixelBytes(int height)
    {
        var dib = Dib(40, 24, 0, 0, 44);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), height);
        dib[40] = 0x33;
        dib[41] = 0x66;
        dib[42] = 0x99;
        var bmp = ZetlClipboardBitmap.AddFileHeader(dib)!;
        using var decoded = SKBitmap.Decode(bmp);
        Assert.NotNull(decoded);
        Assert.Equal(1, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(new SKColor(0x99, 0x66, 0x33), decoded.GetPixel(0, 0));
    }

    [Fact]
    public void PngProducesTopDown32BitDibWithBgraRows()
    {
        using var source = new SKBitmap(2, 2);
        source.SetPixel(0, 0, SKColors.Red);
        source.SetPixel(1, 0, SKColors.Lime);
        source.SetPixel(0, 1, SKColors.Blue);
        source.SetPixel(1, 1, SKColors.White);
        using var image = SKImage.FromBitmap(source);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var input = png.ToArray();
        var original = input.ToArray();

        var dib = ZetlClipboardBitmap.CreateDib(input);

        Assert.Equal(56, dib.Length);
        Assert.Equal(40, Int32(dib, 0));
        Assert.Equal(2, Int32(dib, 4));
        Assert.Equal(-2, Int32(dib, 8));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(12, 2)));
        Assert.Equal(32, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14, 2)));
        Assert.Equal(0, Int32(dib, 16));
        Assert.Equal(16, Int32(dib, 20));
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255, 255, 255, 255, 255 }, dib[40..]);
        Assert.Equal(original, input);
        using var decoded = SKBitmap.Decode(ZetlClipboardBitmap.AddFileHeader(dib));
        Assert.NotNull(decoded);
        Assert.Equal(SKColors.Red, decoded.GetPixel(0, 0));
        Assert.Equal(SKColors.Blue, decoded.GetPixel(0, 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not an image")]
    [InlineData("<html>not a png</html>")]
    public void UndecodableInputDoesNotProduceADib(string input)
    {
        var exception = Record.Exception(() => ZetlClipboardBitmap.CreateDib(System.Text.Encoding.UTF8.GetBytes(input)));
        // Skia may throw ArgumentException itself or return null. Both paths
        // are already handled as staging failures by the clipboard adapter.
        Assert.True(exception is ArgumentException or InvalidDataException, exception?.ToString());
    }

    private static int Int32(byte[] bytes, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));

    private static byte[] Dib(int headerSize, int bpp, int compression, uint colors, int length)
    {
        var dib = new byte[length];
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(0, 4), headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14, 2), (short)bpp);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(16, 4), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(32, 4), colors);
        return dib;
    }
}
