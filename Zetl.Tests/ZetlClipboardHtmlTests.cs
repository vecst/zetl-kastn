using System.Globalization;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace ZETL.Tests;

public sealed class ZetlClipboardHtmlTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("")]
    [InlineData("<p>plain</p>")]
    [InlineData("<p>café — 日本語 🎉</p>")]
    [InlineData("<span>literal <!--EndFragment--> marker</span>")]
    public void EncodedOffsetsSelectExactUtf8BytesAndRoundTrip(string fragment)
    {
        var bytes = ZetlClipboardHtml.EncodeFragment(fragment);
        var header = Encoding.ASCII.GetString(bytes.AsSpan(0, 105));
        Assert.StartsWith("Version:0.9\r\n", header);
        var startHtml = Offset(header, "StartHTML");
        var endHtml = Offset(header, "EndHTML");
        var start = Offset(header, "StartFragment");
        var end = Offset(header, "EndFragment");
        Assert.Equal(105, startHtml);
        Assert.Equal(bytes.Length, endHtml);
        Assert.Equal(Encoding.UTF8.GetBytes(fragment), bytes[start..end]);
        Assert.Equal("<html><body><!--StartFragment-->", Encoding.UTF8.GetString(bytes[startHtml..start]));
        Assert.Equal("<!--EndFragment--></body></html>", Encoding.UTF8.GetString(bytes[end..endHtml]));
        Assert.True(ZetlClipboardHtml.TryExtractFragment(bytes, out var result));
        Assert.Equal(fragment, result);
    }

    [Fact]
    public void EmptyFragmentMatchesTheExistingCfHtmlEnvelope()
    {
        const string expected = "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000169\r\n"
            + "StartFragment:0000000137\r\nEndFragment:0000000137\r\n"
            + "<html><body><!--StartFragment--><!--EndFragment--></body></html>";
        Assert.Equal(Encoding.ASCII.GetBytes(expected), ZetlClipboardHtml.EncodeFragment(""));
    }

    [Theory]
    [InlineData("StartFragment:-1\r\nEndFragment:-1\r\n")]
    [InlineData("StartFragment:999999999999999999999\r\nEndFragment:999999999999999999999\r\n")]
    [InlineData("StartFragment:0000000999\r\nEndFragment:0000001000\r\n")]
    [InlineData("StartFragment:0000000010\r\nEndFragment:0000000001\r\n")]
    [InlineData("Version:0.9\r\n")]
    public void UnusableOffsetsFallBackToByteMarkers(string header)
    {
        var bytes = Encoding.UTF8.GetBytes(header + "<html>é<!--StartFragment--><b>日本 🎉</b><!--EndFragment--></html>\0");
        Assert.True(ZetlClipboardHtml.TryExtractFragment(bytes, out var result));
        Assert.Equal("<b>日本 🎉</b>", result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<p>no envelope</p>")]
    [InlineData("<!--StartFragment-->unfinished")]
    [InlineData("<!--EndFragment-->wrong order<!--StartFragment-->")]
    [InlineData("StartFragment:2147483648\r\nEndFragment:2147483649\r\n")]
    public void MissingOrMalformedEnvelopesReturnFalse(string input)
    {
        Assert.False(ZetlClipboardHtml.TryExtractFragment(Encoding.UTF8.GetBytes(input), out var result));
        Assert.Null(result);
    }

    [Fact]
    public void OffsetsAreCaseInsensitiveAndMaySelectEmptyOrUnmarkedFragments()
    {
        const string header = "startfragment:  0000000053\r\nendfragment:\t0000000055\r\n";
        Assert.Equal(53, Encoding.ASCII.GetByteCount(header));
        Assert.True(ZetlClipboardHtml.TryExtractFragment(Encoding.UTF8.GetBytes(header + "é"), out var result));
        Assert.Equal("é", result);
        var empty = Encoding.ASCII.GetBytes("StartFragment:0\r\nEndFragment:0\r\n");
        Assert.True(ZetlClipboardHtml.TryExtractFragment(empty, out result));
        Assert.Equal("", result);
    }

    [Fact]
    public void HeaderSearchIsBoundedAndLateMarkersStillWork()
    {
        var prefix = new string(' ', 4096);
        var bytes = Encoding.UTF8.GetBytes(prefix + "StartFragment:0\r\nEndFragment:0\r\n");
        Assert.False(ZetlClipboardHtml.TryExtractFragment(bytes, out _));
        bytes = Encoding.UTF8.GetBytes(prefix + "<!--StartFragment-->late café<!--EndFragment-->");
        Assert.True(ZetlClipboardHtml.TryExtractFragment(bytes, out var result));
        Assert.Equal("late café", result);
    }

    [Fact]
    public void LargeFragmentEncodingAvoidsWholeDocumentStringCopies()
    {
        var fragment = "<p>" + new string('x', 1024 * 1024) + "日本 🎉</p>";
        for (var i = 0; i < 3; i++) _ = ZetlClipboardHtml.EncodeFragment(fragment);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var encoded = ZetlClipboardHtml.EncodeFragment(fragment);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"Large HTML fragment: payload bytes={encoded.Length}, allocated bytes={allocated}");
        // Keep room for the small ASCII header. This rules out UTF-16 copies
        // proportional to fragment size while avoiding timing-based assertions.
        Assert.InRange(allocated, encoded.Length, encoded.Length + 4096L);
        Assert.True(ZetlClipboardHtml.TryExtractFragment(encoded, out var result));
        Assert.Equal(fragment, result);
    }

    private static int Offset(string header, string label) => int.Parse(
        header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Single(line => line.StartsWith(label + ":", StringComparison.Ordinal))[(label.Length + 1)..],
        CultureInfo.InvariantCulture);
}
