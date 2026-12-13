using System.Runtime.InteropServices;
using ZETL;
using ZETL.KeyHelper;

if (args is ["--version"])
{
    Console.WriteLine($"Zetl key helper, protocol {KeyHelperProtocol.Version}");
    return 0;
}
if (args.Length != 0 || !OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("Run the Linux key helper through its installed systemd socket/service.");
    return 1;
}
try
{
    using var listener = LinuxKeyHelperEndpoint.TakeSystemdListener();
    using var shutdown = new CancellationTokenSource();
    using var term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; shutdown.Cancel(); });
    using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, context => { context.Cancel = true; shutdown.Cancel(); });
    using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, context => { context.Cancel = true; shutdown.Cancel(); });
    var monitor = new KeyHelperSeatMonitor(() => LinuxKeyHelperIdentity.ReadSeat("seat0"));
    var monitoring = Task.Run(() => monitor.RunAsync(shutdown.Token));
    Task? sleepMonitoring = null;
    try
    {
        // Socket activation can queue the first client before our worker ran.
        // Sample authorization before admitting it, with a bounded startup wait.
        await monitor.InitialSample.WaitAsync(TimeSpan.FromSeconds(1), shutdown.Token);
        var service = new KeyHelperService(() => monitor.Current,
            () => new LinuxServiceKeyboard(new LinuxKeyboardBackend(Console.Error.WriteLine,
                allowInjectedInputForTesting: false, acceptDevicePath: LinuxKeyHelperDeviceSeat.Allows,
                handleProcessSignals: false)), Console.Error.WriteLine);
        var sleep = new KeyHelperSleepInhibitor(() => monitor.Current,
            () => service.ConnectionCompletion, LinuxKeyHelperSleepInhibitor.Acquire, Console.Error.WriteLine);
        sleepMonitoring = Task.Run(() => sleep.RunAsync(shutdown.Token));
        await sleep.InitialAttempt.WaitAsync(TimeSpan.FromSeconds(1), shutdown.Token);
        await service.RunAsync(listener, shutdown.Token);
    }
    finally
    {
        shutdown.Cancel();
        await monitoring;
        if (sleepMonitoring is not null) await sleepMonitoring;
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Key helper startup failed: {ex.Message}");
    return 1;
}
