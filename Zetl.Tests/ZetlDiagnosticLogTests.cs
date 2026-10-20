using System.Text;
using Xunit;

namespace ZETL.Tests;

public sealed class ZetlDiagnosticLogTests : IDisposable
{
    private readonly string directory = Path.Combine(
        Path.GetTempPath(), "ZetlDiagnosticLogTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void StartupMessagesAppendInOrderAndShutdownDrainsTheQueue()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "diagnostics.log");
        File.WriteAllText(path, "previous run\n");

        using (var log = new ZetlDiagnosticLog())
        {
            log.Log("store loading");
            log.Start(path);
            log.Log("host ready");
        }

        var lines = File.ReadAllLines(path);
        Assert.Equal(3, lines.Length);
        Assert.Equal("previous run", lines[0]);
        Assert.Matches(@"^\[\d{2}:\d{2}:\d{2}\.\d{3}\] store loading$", lines[1]);
        Assert.EndsWith("] host ready", lines[2]);
    }

    [Fact]
    public void OversizedLogKeepsRecentWholeUtf8Lines()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "diagnostics.log");
        var oldLine = new string('x', 1000) + "\n";
        var recentLine = "recent café " + new string('y', 500) + "\n";
        var recent = string.Concat(Enumerable.Repeat(recentLine, 400));
        File.WriteAllText(path, string.Concat(Enumerable.Repeat(oldLine, 1100)) + recent,
            new UTF8Encoding(false));

        using (var log = new ZetlDiagnosticLog())
        {
            log.Start(path);
            log.Log("new run");
        }

        var content = File.ReadAllText(path);
        Assert.Contains(recent, content);
        Assert.EndsWith("] new run", File.ReadAllLines(path)[^1]);
        Assert.True(new FileInfo(path).Length < 251_000);
        Assert.StartsWith(oldLine, content);
        Assert.DoesNotContain('\uFFFD', content);
    }

    [Fact]
    public void FileFailureAndLateShutdownCallbacksDoNotThrow()
    {
        Directory.CreateDirectory(directory);
        var blocker = Path.Combine(directory, "file-instead-of-directory");
        File.WriteAllText(blocker, "keep");
        var log = new ZetlDiagnosticLog();
        log.Start(Path.Combine(blocker, "diagnostics.log"));
        log.Log("cannot be written");
        log.Dispose();
        log.Log("late callback");
        log.Dispose();

        Assert.Equal("keep", File.ReadAllText(blocker));
    }

    [Fact]
    public async Task ShutdownDrainsMessagesFromConcurrentCallbacks()
    {
        var path = Path.Combine(directory, "nested", "diagnostics.log");
        using var log = new ZetlDiagnosticLog();
        log.Start(path);
        log.Log("before shutdown");
        await Task.Run(() => Parallel.For(0, 1000, i => log.Log($"callback {i}")));
        log.Dispose();

        var lines = File.ReadAllLines(path);
        Assert.Equal(1001, lines.Length);
        Assert.EndsWith("] before shutdown", lines[0]);
        Assert.All(Enumerable.Range(0, 1000), i =>
            Assert.Contains(lines, line => line.EndsWith($"] callback {i}", StringComparison.Ordinal)));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
