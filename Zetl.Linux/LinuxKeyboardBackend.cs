using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZETL;

/// <summary>
/// Linux global shortcuts by grab-and-forward: every physical keyboard is
/// exclusively grabbed (EVIOCGRAB) and each event Chordl does not suppress is
/// re-emitted through one uinput virtual keyboard, which is also where replayed
/// chords come from. See docs/linux-port.md for the model and safety rules.
///
/// Safety properties, each exercised on hardware before this left the spike:
/// a keyboard is grabbed only while no key on it is held, so the desktop never
/// keeps a key whose release Zetl swallowed; every exit path releases the keys
/// the virtual keyboard holds before the grabs end; a failing handler or
/// reader fails open; and holding both Shift keys while pressing Escape
/// releases every keyboard no matter what Chordl's state is.
/// </summary>
internal sealed class LinuxKeyboardBackend : IKeyboardBackend
{
    public const string DefaultVirtualDeviceName = "Zetl virtual keyboard";
    private const string InputDirectory = "/dev/input";
    private static readonly TimeSpan GrabSettle = TimeSpan.FromMilliseconds(100);
    // A device node appears before udev grants the input group access to it.
    private static readonly TimeSpan PermissionGrace = TimeSpan.FromSeconds(2);

    private readonly Action<string> log;
    private readonly bool allowVirtualDevices;
    private readonly string virtualDeviceName;
    private readonly Func<string, bool> acceptDeviceName;
    private readonly Func<string, bool>? acceptDevicePath;
    private readonly bool handleProcessSignals;
    private readonly Dictionary<string, Source> sources = [];
    private readonly HashSet<string> reportedDenied = [];
    private readonly Dictionary<string, long> deniedSince = [];
    private readonly List<PosixSignalRegistration> signalRegistrations = [];
    private LinuxKeyboardRouter? router;
    private int outputDescriptor = -1;
    private string? outputSysName;
    private (int Read, int Write) wake = (-1, -1);
    private int inotifyDescriptor = -1;
    private Thread? readerThread;
    private int nextSourceId;
    private volatile bool stopping;
    private int disposed;

    /// <param name="allowInjectedInputForTesting">
    /// Also grab virtual (uinput) keyboards. Zetl normally takes only physical
    /// keyboards, the counterpart of Windows ignoring injected input; tests drive
    /// it through synthetic keyboards instead.
    /// </param>
    /// <param name="acceptDeviceName">Limits which keyboards are taken, by name (tests).</param>
    public LinuxKeyboardBackend(
        Action<string> log,
        bool allowInjectedInputForTesting,
        string virtualDeviceName = DefaultVirtualDeviceName,
        Func<string, bool>? acceptDeviceName = null,
        Func<string, bool>? acceptDevicePath = null,
        bool handleProcessSignals = true)
    {
        this.log = log;
        allowVirtualDevices = allowInjectedInputForTesting;
        this.virtualDeviceName = virtualDeviceName;
        this.acceptDeviceName = acceptDeviceName ?? (_ => true);
        this.acceptDevicePath = acceptDevicePath;
        this.handleProcessSignals = handleProcessSignals;
    }

    /// <summary>The kernel name of the virtual keyboard ("input42"), once started.</summary>
    public string? VirtualSysName => outputSysName;

    public string? SetupProblem { get; private set; }
    public event Action? Stopped;

    public bool Start(Func<int, bool, bool, bool, bool> handleKeyEvent)
    {
        if (!OperatingSystem.IsLinux() || router is not null) return false;

        outputDescriptor = LinuxEvdev.CreateVirtualKeyboard(virtualDeviceName);
        if (outputDescriptor < 0)
        {
            log($"Linux keyboard: can't create a virtual keyboard through /dev/uinput "
                + $"({LinuxPosix.ErrorText(-outputDescriptor)}). Zetl needs write access to "
                + "/dev/uinput to forward keys; global shortcuts are off.");
            outputDescriptor = -1;
            SetupProblem = LinuxKeyboardSetup.Explain(uinputDenied: true);
            log($"Linux keyboard: {SetupProblem}");
            return false;
        }

        outputSysName = LinuxEvdev.GetVirtualSysName(outputDescriptor);
        router = new LinuxKeyboardRouter(new DescriptorOutput(outputDescriptor), handleKeyEvent, log);
        router.PanicRequested += OnPanic;
        // Compile the chord path now rather than inside the first tap's key event.
        ZetlChordInjection.BuildCtrlChord(Chordl.ChordlKeys.VK_V, false, false, false, false, false);
        wake = LinuxPosix.CreateWakePipe();
        inotifyDescriptor = LinuxEvdev.WatchDirectory(InputDirectory, LinuxEvdev.InCreate | LinuxEvdev.InAttrib);
        if (inotifyDescriptor < 0)
        {
            log("Linux keyboard: can't watch /dev/input; keyboards plugged in later need a restart.");
        }

        Scan(reportDenied: true);
        if (sources.Count == 0 && reportedDenied.Count > 0)
        {
            log("Linux keyboard: no keyboard could be opened; global shortcuts are off.");
            SetupProblem = LinuxKeyboardSetup.Explain(uinputDenied: false);
            log($"Linux keyboard: {SetupProblem}");
            ReleaseEverything();
            return false;
        }

        if (sources.Count == 0)
        {
            log("Linux keyboard: no keyboard found yet; waiting for one to be connected.");
        }

        foreach (var signal in handleProcessSignals ? new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGINT } : [])
        {
            // Release before the default handling ends the process; never cancel it.
            signalRegistrations.Add(PosixSignalRegistration.Create(signal, _ => Dispose()));
        }

        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        readerThread = new Thread(ReadLoop)
        {
            IsBackground = true,
            Name = "Zetl Linux keyboard"
        };
        readerThread.Start();
        return true;
    }

    public Task<bool> SendChord(int vkCode, bool includeShift, bool restoreCtrl, bool restoreShift) =>
        Task.FromResult(router?.SendChord(vkCode, includeShift) ?? false);

    public Task<bool> SendPaste() => SendChord(Chordl.ChordlKeys.VK_V, false, false, false);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1) return;
        stopping = true;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        if (wake.Write >= 0) LinuxPosix.Signal(wake.Write);
        if (readerThread is { } thread && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromSeconds(1));
        }

        ReleaseEverything();
        foreach (var registration in signalRegistrations) registration.Dispose();
        signalRegistrations.Clear();
    }

    private void OnProcessExit(object? sender, EventArgs e) => Dispose();

    private void ReadLoop()
    {
        var scratch = new byte[LinuxEvdev.InputEventSize * 64];
        var events = new List<LinuxInputEvent>(64);
        try
        {
            while (!stopping)
            {
                var grabbed = sources.Values.Where(source => source.Grabbed).ToList();
                var descriptors = new List<int> { wake.Read };
                if (inotifyDescriptor >= 0) descriptors.Add(inotifyDescriptor);
                descriptors.AddRange(grabbed.Select(source => source.Descriptor));
                var waiting = sources.Values.Any(source => !source.Grabbed);
                var ready = LinuxPosix.Poll(descriptors, waiting ? 50 : acceptDevicePath is not null ? 250 : deniedSince.Count > 0 ? 500 : -1);
                if (stopping) break;

                if (ready[0]) LinuxPosix.Drain(wake.Read);
                if (inotifyDescriptor >= 0 && ready[1])
                {
                    LinuxPosix.Drain(inotifyDescriptor);
                    Scan(reportDenied: false);
                }
                else if (deniedSince.Count > 0 || acceptDevicePath is not null)
                {
                    // Retry refused devices; report the ones still refused after the grace.
                    Scan(reportDenied: false);
                }

                var offset = inotifyDescriptor >= 0 ? 2 : 1;
                for (var i = 0; i < grabbed.Count && !stopping; i++)
                {
                    if (acceptDevicePath is not null && !acceptDevicePath(Path.Combine(InputDirectory, grabbed[i].Node)))
                    {
                        RemoveSource(grabbed[i], "seat authorization changed");
                        continue;
                    }
                    if (ready[offset + i]) ReadSource(grabbed[i], scratch, events);
                }

                if (!stopping) GrabWaitingSources();
            }
        }
        catch (Exception ex)
        {
            // Fail open: hand every keyboard back to the desktop untouched.
            log($"Linux keyboard: reader failed ({ex.GetType().Name}: {ex.Message}); "
                + "keyboards released and global shortcuts are off.");
            stopping = true;
            ReleaseEverything();
        }
        finally { Stopped?.Invoke(); }
    }

    private void ReadSource(Source source, byte[] scratch, List<LinuxInputEvent> events)
    {
        var count = LinuxEvdev.ReadEvents(source.Descriptor, scratch, events);
        foreach (var inputEvent in events)
        {
            if (stopping) return;
            if (source.Dropping)
            {
                if (!inputEvent.IsReport) continue;
                source.Dropping = false;
                router!.Resync(source.Id, LinuxEvdev.GetPressedKeys(source.Descriptor) ?? []);
                if (source.Controls?.VolumeInfo is not null)
                {
                    LinuxEvdev.Write(source.ControlsDescriptor, new(LinuxEvdev.EvAbs,
                        LinuxKeyboardCapabilities.AbsoluteVolume, BitConverter.ToInt32(LinuxEvdev.GetVolumeInfo(source.Descriptor))));
                    LinuxEvdev.Write(source.ControlsDescriptor, LinuxInputEvent.Synchronize());
                }
                continue;
            }

            if (inputEvent.IsDropped)
            {
                log($"Linux keyboard: events dropped on {source.Name}; resynchronizing.");
                source.Dropping = true;
                continue;
            }

            if (source.ControlsDescriptor >= 0)
            {
                if (inputEvent.Type is LinuxEvdev.EvRel or LinuxEvdev.EvAbs)
                    LinuxEvdev.Write(source.ControlsDescriptor, inputEvent);
                else if (inputEvent.IsReport)
                    LinuxEvdev.Write(source.ControlsDescriptor, inputEvent);
            }
            router!.Route(source.Id, inputEvent);
        }

        if (count < 0)
        {
            RemoveSource(source, LinuxPosix.ErrorText(-count));
        }
    }

    /// <summary>
    /// Grabs each waiting keyboard once it has held no key for a short settle
    /// time. A keyboard with a key down is left alone: if Zetl grabbed it, the
    /// desktop would keep that key pressed forever, its release going to Zetl.
    /// </summary>
    private void GrabWaitingSources()
    {
        foreach (var source in sources.Values.Where(source => !source.Grabbed).ToList())
        {
            if (acceptDevicePath is not null && !acceptDevicePath(Path.Combine(InputDirectory, source.Node)))
            {
                RemoveSource(source, "seat authorization changed");
                continue;
            }
            var pressed = LinuxEvdev.GetPressedKeys(source.Descriptor);
            if (pressed is null)
            {
                RemoveSource(source, "unreadable");
                continue;
            }

            if (pressed.Count > 0)
            {
                source.ClearSince = null;
                if (!source.AnnouncedWait)
                {
                    log($"Linux keyboard: waiting for keys to be released on {source.Name} before taking it.");
                    source.AnnouncedWait = true;
                }

                continue;
            }

            var now = Stopwatch.GetTimestamp();
            source.ClearSince ??= now;
            if (Stopwatch.GetElapsedTime(source.ClearSince.Value, now) < GrabSettle) continue;

            var error = LinuxEvdev.Grab(source.Descriptor, enabled: true);
            if (error != 0)
            {
                log($"Linux keyboard: can't take {source.Name} ({source.Node}): {LinuxPosix.ErrorText(error)}. "
                    + "Its shortcuts are unavailable.");
                RemoveSource(source, reason: null);
                continue;
            }

            // A key pressed in the instant before the grab reached the desktop as a
            // press whose release would now come to Zetl. Let go and wait again.
            if (LinuxEvdev.GetPressedKeys(source.Descriptor) is not { Count: 0 })
            {
                LinuxEvdev.Grab(source.Descriptor, enabled: false);
                source.ClearSince = null;
                continue;
            }

            // Whatever is queued was delivered to the desktop before the grab.
            LinuxEvdev.ReadEvents(source.Descriptor, new byte[LinuxEvdev.InputEventSize * 64], []);
            source.Grabbed = true;
            router!.AddSource(source.Id);
            log($"Linux keyboard: took {source.Name} ({source.Node}).");
        }
    }

    /// <summary>
    /// Opens keyboards not yet tracked. A refusal is reported at once on the
    /// first scan, but a device that just appeared gets a grace period, since
    /// udev applies its permissions a moment after the node exists.
    /// </summary>
    private void Scan(bool reportDenied)
    {
        IEnumerable<string> nodes;
        try
        {
            nodes = Directory.EnumerateFiles(InputDirectory, "event*").Select(Path.GetFileName).OfType<string>().ToList();
        }
        catch (IOException ex)
        {
            log($"Linux keyboard: can't list {InputDirectory}: {ex.Message}");
            return;
        }

        foreach (var gone in deniedSince.Keys.Except(nodes).ToList()) deniedSince.Remove(gone);
        foreach (var node in nodes.Order(StringComparer.Ordinal))
        {
            if (stopping || sources.ContainsKey(node) || !IsCandidate(node, out var name)) continue;

            var path = Path.Combine(InputDirectory, node);
            var descriptor = LinuxEvdev.OpenDevice(path);
            if (descriptor < 0)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp();
                var firstDenied = deniedSince.TryGetValue(node, out var since) ? since : deniedSince[node] = now;
                var stillDenied = reportDenied
                    || System.Diagnostics.Stopwatch.GetElapsedTime(firstDenied, now) >= PermissionGrace;
                if (stillDenied)
                {
                    deniedSince.Remove(node);
                }

                // Report each lasting refusal once.
                if (stillDenied && reportedDenied.Add(node))
                {
                    log($"Linux keyboard: can't open {path} ({name}): {LinuxPosix.ErrorText(-descriptor)}. "
                        + "Zetl needs read/write access to keyboard devices (usually the 'input' group).");
                }

                continue;
            }

            if (!LinuxEvdev.IsKeyboard(descriptor))
            {
                LinuxPosix.Close(descriptor);
                continue;
            }

            reportedDenied.Remove(node);
            deniedSince.Remove(node);
            var source = new Source(nextSourceId++, node, name, descriptor);
            try
            {
                source.Controls = LinuxEvdev.GetKeyboardControls(descriptor);
                if (source.Controls is not null)
                {
                    // A separate keyboard-class output preserves accessory axes
                    // without changing the shared keyboard's modifier/key state.
                    // Only wheel/volume events go here; keys stay in the router.
                    source.ControlsDescriptor = LinuxEvdev.CreateVirtualKeyboard($"{virtualDeviceName} controls {source.Id}", source.Controls);
                    if (source.ControlsDescriptor < 0)
                        throw new IOException("Cannot create the keyboard wheel/volume output.");
                    source.ControlsSysName = LinuxEvdev.GetVirtualSysName(source.ControlsDescriptor);
                }
                sources[node] = source;
            }
            catch (IOException ex)
            {
                LinuxEvdev.DestroyVirtualKeyboard(source.ControlsDescriptor);
                LinuxPosix.Close(descriptor);
                log($"Linux keyboard: leaving {name} untouched: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Decides from sysfs, without opening the device, whether a node is a
    /// keyboard Zetl should take: never its own virtual keyboard, and virtual
    /// devices only when testing.
    /// </summary>
    private bool IsCandidate(string node, out string name)
    {
        var device = $"/sys/class/input/{node}/device";
        name = ReadSysfs($"{device}/name") ?? node;
        if (outputSysName is not null && Directory.Exists($"/sys/class/input/{outputSysName}/{node}")) return false;
        if (sources.Values.Any(source => source.ControlsSysName is { } sysName
            && Directory.Exists($"/sys/class/input/{sysName}/{node}"))) return false;
        if (name == virtualDeviceName) return false;
        if (!acceptDeviceName(name)) return false;
        if (acceptDevicePath is not null && !acceptDevicePath(Path.Combine(InputDirectory, node))) return false;
        if (!allowVirtualDevices && IsVirtual(device)) return false;

        var keys = ParseBitmap(ReadSysfs($"{device}/capabilities/key"));
        var types = ParseBitmap(ReadSysfs($"{device}/capabilities/ev"));
        return LinuxKeyboardCapabilities.IsKeyboard(types, keys,
            ParseBitmap(ReadSysfs($"{device}/capabilities/rel")),
            ParseBitmap(ReadSysfs($"{device}/capabilities/abs")));
    }

    // Uinput keyboards live under /sys/devices/virtual. The device link is
    // relative to the real event directory, not /sys/class/input, so it must be
    // resolved by the kernel: lexical resolution made every device look physical.
    internal static bool IsVirtual(string device) =>
        LinuxPosix.RealPath(device)?.StartsWith("/sys/devices/virtual/", StringComparison.Ordinal) == true;

    private static string? ReadSysfs(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses a sysfs capability bitmap: hexadecimal words of 64 bits, most
    /// significant first, so the last word holds bits 0-63.
    /// </summary>
    internal static ulong[] ParseBitmap(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var bits = new ulong[words.Length];
        for (var i = 0; i < words.Length; i++)
        {
            bits[words.Length - 1 - i] = Convert.ToUInt64(words[i], 16);
        }

        return bits;
    }

    private void RemoveSource(Source source, string? reason)
    {
        if (source.Grabbed)
        {
            router?.RemoveSource(source.Id);
            LinuxEvdev.Grab(source.Descriptor, enabled: false);
        }

        LinuxPosix.Close(source.Descriptor);
        LinuxEvdev.DestroyVirtualKeyboard(source.ControlsDescriptor);
        sources.Remove(source.Node);
        if (reason is not null) log($"Linux keyboard: {source.Name} ({source.Node}) is gone ({reason}).");
    }

    private void OnPanic()
    {
        stopping = true;
        foreach (var source in sources.Values.ToList())
        {
            if (source.Grabbed) LinuxEvdev.Grab(source.Descriptor, enabled: false);
            LinuxPosix.Close(source.Descriptor);
            LinuxEvdev.DestroyVirtualKeyboard(source.ControlsDescriptor);
        }

        sources.Clear();
        log("Linux keyboard: every keyboard released; restart Zetl to turn global shortcuts back on.");
    }

    /// <summary>
    /// Every exit path ends here: release the keys the virtual keyboard holds,
    /// let the desktop process those releases, then end the grabs and destroy
    /// the virtual keyboard. Idempotent.
    /// </summary>
    private void ReleaseEverything()
    {
        lock (sources)
        {
            if (router is not null && outputDescriptor >= 0)
            {
                router.ReleaseAll();
                router.Close();
                Thread.Sleep(50);
            }

            foreach (var source in sources.Values)
            {
                if (source.Grabbed) LinuxEvdev.Grab(source.Descriptor, enabled: false);
                LinuxPosix.Close(source.Descriptor);
                LinuxEvdev.DestroyVirtualKeyboard(source.ControlsDescriptor);
            }

            sources.Clear();
            LinuxEvdev.DestroyVirtualKeyboard(outputDescriptor);
            outputDescriptor = -1;
            LinuxPosix.Close(inotifyDescriptor);
            inotifyDescriptor = -1;
            LinuxPosix.Close(wake.Read);
            LinuxPosix.Close(wake.Write);
            wake = (-1, -1);
        }
    }

    private sealed class Source(int id, string node, string name, int descriptor)
    {
        public int Id { get; } = id;
        public string Node { get; } = node;
        public string Name { get; } = name;
        public int Descriptor { get; } = descriptor;
        public bool Grabbed { get; set; }
        public bool Dropping { get; set; }
        public bool AnnouncedWait { get; set; }
        public LinuxKeyboardControls? Controls { get; set; }
        public int ControlsDescriptor { get; set; } = -1;
        public string? ControlsSysName { get; set; }
        public long? ClearSince { get; set; }
    }

    private sealed class DescriptorOutput(int descriptor) : ILinuxKeyboardOutput
    {
        public void Write(LinuxInputEvent inputEvent) => LinuxEvdev.Write(descriptor, inputEvent);
    }
}
