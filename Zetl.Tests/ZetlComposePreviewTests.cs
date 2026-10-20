extern alias ZetlApp;

using Xunit;
using Preview = ZetlApp::ZETL.ZetlComposePreview;

namespace ZETL.Tests;

public sealed class ZetlComposePreviewTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Preview.MaxCharacters)]
    public void SmallAndExactSizeOutputUsesTheOriginalString(int length)
    {
        var text = new string('x', length);
        var preview = Preview.Create(text);
        Assert.Same(text, preview.Text);
        Assert.Equal(length, preview.FullLength);
        Assert.False(preview.IsLimited);
    }

    [Fact]
    public void ALongLineIsBoundedWithoutChangingTheFullText()
    {
        var text = new string('x', Preview.MaxCharacters + 100) + "tail";
        var preview = Preview.Create(text);
        Assert.Equal(Preview.MaxCharacters, preview.Text.Length);
        Assert.StartsWith(preview.Text, text);
        Assert.Equal(text.Length, preview.FullLength);
        Assert.True(preview.IsLimited);
        Assert.EndsWith("tail", text);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void ManyShortLinesUseTheLineBudgetAndPreserveLineEndings(string newline)
    {
        var exact = string.Join(newline, Enumerable.Range(1, Preview.MaxLines));
        Assert.Same(exact, Preview.Create(exact).Text);
        var text = exact + newline + "last line";
        var preview = Preview.Create(text);
        Assert.Equal(exact, preview.Text);
        Assert.True(preview.IsLimited);
        Assert.Equal(text.Length, preview.FullLength);
    }

    [Theory]
    [InlineData("😀")]
    [InlineData("\r\n")]
    public void CharacterBudgetDoesNotSplitSurrogateOrCrLfPairs(string pair)
    {
        var prefix = new string('x', Preview.MaxCharacters - 1);
        var preview = Preview.Create(prefix + pair + "tail");
        Assert.Equal(prefix, preview.Text);
        Assert.True(preview.IsLimited);
    }
}
