using System.Collections.Concurrent;

namespace ZETL;

// Logging can begin while the host is loading stores, before its data path and
// writer are ready. Producers only enqueue; file access stays off the key hook.
internal sealed class ZetlDiagnosticLog : IDisposable
{
    private readonly BlockingCollection<string> lines = [];
    private Thread? worker;

    public void Start(string path)
    {
        if (worker is not null)
        {
            throw new InvalidOperationException("The diagnostic log is already started.");
        }

        worker = new Thread(() => ProcessLines(path))
        {
            IsBackground = true,
            Name = "Zetl diagnostics"
        };
        worker.Start();
    }

    public void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        try
        {
            lines.Add(line);
        }
        catch (InvalidOperationException)
        {
            // Shutdown can complete the queue while a final callback is logging.
        }
    }

    public void Dispose()
    {
        lines.CompleteAdding();
        worker?.Join(TimeSpan.FromSeconds(1));
        // Keep the completed queue available to late callbacks. Disposing it
        // would make those callers throw instead of quietly ignoring the line.
    }

    private void ProcessLines(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            TrimLog(path);
            using var writer = new StreamWriter(path, append: true)
            {
                AutoFlush = true
            };
            foreach (var line in lines.GetConsumingEnumerable())
            {
                writer.WriteLine(line);
            }
        }
        catch
        {
            // Diagnostics must never interfere with keyboard handling.
        }
    }

    // At startup, keep the most recent quarter of a log that exceeds 1 MB.
    private static void TrimLog(string path)
    {
        const long maxLogBytes = 1_000_000;
        var info = new FileInfo(path);
        if (!info.Exists || info.Length <= maxLogBytes)
        {
            return;
        }

        var bytes = File.ReadAllBytes(path);
        var keepFrom = bytes.Length - (int)(maxLogBytes / 4);
        // Start at the first whole line inside the kept window.
        while (keepFrom < bytes.Length && bytes[keepFrom - 1] != (byte)'\n')
        {
            keepFrom++;
        }

        File.WriteAllBytes(path, bytes[keepFrom..]);
    }
}
