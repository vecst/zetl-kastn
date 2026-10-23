using Xunit;

namespace ZETL.Tests;

public sealed class LinuxInputAccessAuditTests
{
    private const string Keyboard = "400060000000\n"; // Sysfs includes a trailing newline; A, C, LeftCtrl.

    [Theory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    public void AuditChecksKeyboardReadAndUinputWriteSeparately(bool read, bool write, int expected)
    {
        var attempts = new List<(string, FileAccess)>();
        var result = LinuxInputAccessAudit.Run(["/dev/input/event0"], _ => Keyboard, (path, access) =>
        {
            attempts.Add((path, access));
            return access == FileAccess.Read ? read : write;
        }, new StringWriter());
        Assert.Equal(expected, result);
        Assert.Equal(new[] { ("/dev/input/event0", FileAccess.Read), ("/dev/uinput", FileAccess.Write) }, attempts);
    }

    [Fact]
    public void MissingOrUnreadableMetadataCannotBeReportedAsCompletedMigration()
    {
        var result = LinuxInputAccessAudit.Run(["known", "unknown"], path =>
            path == "known" ? Keyboard : throw new UnauthorizedAccessException(), (_, _) => false, new StringWriter());
        Assert.Equal(2, result);
        Assert.Equal(2, LinuxInputAccessAudit.Run([], _ => Keyboard, (_, _) => false, new StringWriter()));
    }

    [Fact]
    public void OtherInputTypesDoNotMakeTheKeyboardAuditFail()
    {
        var attempted = new List<string>();
        Assert.Equal(0, LinuxInputAccessAudit.Run(["keyboard", "mouse"], path => path == "keyboard" ? Keyboard : "7",
            (path, _) => { attempted.Add(path); return false; }, new StringWriter()));
        Assert.DoesNotContain("mouse", attempted);
    }
}
