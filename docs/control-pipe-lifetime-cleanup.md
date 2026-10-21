# Control-Pipe Lifetime Cleanup

CR-06, October 20, 2026, starting from `348cfa9` on
`codex/abstraction-cleanup`. See the [worklist](code-reduction-worklist.md) for
the queue and cumulative source accounting.

## Responsibility and preserved behavior

[`ZetlControlPipeListener`](../Zetl.Core/ZetlControlPipeListener.cs) now owns
start, cancellation, accept/recovery, replacement listeners, stream disposal
and the named-pipe factory. Both hosts delegate their lifetime to this Core
owner. It accepts a connection handler, pipe direction and an optional handler
for outer I/O/access failures; it does not parse requests or decide shutdown.

[`ZetlControlServer`](../Zetl.Core/ZetlControlChannel.cs) retains its input-only
pipe, raw trimmed command lines, 256-character acceptance check and request
callback. Its connection handler still absorbs I/O/cancellation failures. Its
outer I/O/access failures are logged and stop the loop, including when no log
callback was supplied.

[`KastnControlServer`](../Kastn.App/KastnActivation.cs) retains its duplex pipe,
JSON parsing, 4,096-character acceptance check, pending activation request and
shutdown callbacks. Its parsing and shutdown methods were compared with the
preceding commit and are unchanged. With no outer failure handler, listener
I/O/access faults still propagate to its disposer. Unexpected callback failures
also remain observable through disposal for both hosts.

Initial listener creation remains before the accept loop's try/finally, as it
was in both original implementations. Byte transmission, asynchronous operation,
current-user access, instance count and host-specific name normalization remain
unchanged. The existing start/dispose semantics are preserved.

Each successful accept creates the successor **before serving or disposing the
current connection**. Recovery from a spoiled accept likewise creates a
replacement before disposing the spoiled instance. Unix server instances share
a socket; losing the last instance between connections can reset queued clients.
That ownership rule now has one implementation and a real Unix regression check.

The hosts retain different line parsing, exception policies and shutdown
behavior. Kastn still awaits consent, flushes the reply, then confirms closure;
approved replies lost to a disconnected requester still trigger abandonment.
Line lengths remain acceptance checks after reading, not new bounded framing.
The separate versioned project IPC server was not changed.

## Source accounting

| Production source | Before | After | Net |
| --- | ---: | ---: | ---: |
| `ZetlControlChannel.cs` | 144 | 88 | -56 |
| `KastnActivation.cs` | 207 | 136 | -71 |
| New `ZetlControlPipeListener.cs` | 0 | 87 | +87 |
| **Combined** | **351** | **311** | **-40** |

The owner uses a primary constructor for its four inputs, consistent with the
repository's C# style. The count includes its entire implementation and all
changed callers. Production becomes **249 C# files / 56,480 lines**, a cumulative
worklist reduction of **192 lines** from 56,672. The permanent test addition is
193 lines in [`ZetlControlPipeTests`](../Zetl.Tests/ZetlControlPipeTests.cs),
counted separately. No runtime or allocation reduction is claimed: this adds one
owner and bound callbacks per server lifetime while sharing the transport policy.

## Characterization and platform checks

Twelve new real-pipe cases cover both hosts:

- Repeated Start, a second requester queued while the first callback is blocked,
  and a later request after both connections finish.
- Disconnect without a request, empty/oversized lines, malformed/null Kastn JSON,
  exact acceptance limits, Zetl trimming and a following valid request.
- Cancellation while waiting for a connection or an unfinished request.
- Different access-failure policies and propagation of unexpected callbacks.

The first test draft incorrectly required Windows to complete a second connect
before the current handler returned. Both original hosts timed out under that
assumption. Windows may leave that connect pending; Unix can queue it in the
socket backlog. The corrected test releases the Windows handler before awaiting
the queued send. On Unix it requires the queued client to write and disconnect
before releasing the first handler. The corrected baseline passed **18 cases**
on Windows, including the six existing application-lifetime cases, before any
production extraction.

After extraction, **48 Windows pipe/lifecycle/application-lifetime cases passed**.
Existing shutdown decision, unfinished UI decision cancellation and lost-reply
abandonment coverage is included. The early-disconnect checks exercise real
connection/read boundaries; they do not deterministically force every operating
system's spoiled-accept IOException branch.

The WSL distribution `AlmaLinux-10` reported **AlmaLinux 10.1**. Because it had no
.NET CLI installed, an ignored self-contained Linux runner was published using
the cached .NET 10.0.8 runtime pack. It links the actual production control
sources and permanent test source, directly invokes the 12 cases, and adds the
two real shutdown consent/reply checks. Both original and extracted versions
passed **14 Unix cases**. This is pipe validation on Linux, not a full Linux
application/UI or desktop smoke pass.

The same extracted self-contained runner subsequently passed **14 cases
directly on an AerynOS 2026.08 x86-64 desktop**, using Linux
`7.2.9-66.stable`. It ran over SSH in an isolated temporary directory, which was
removed afterward. The host had no .NET CLI installed; no runtime installation
was needed. Its output is retained locally as
`artifacts/test-results/cr06/cr06-aerynos-after.log`. This adds native AerynOS
pipe evidence; it does not exercise graphical desktop behavior.

A separate ignored negative-control copy deliberately moved successor creation
until after connection disposal. The Unix queued-request case then timed out
waiting for its second message and the runner exited with failure. Both real
implementations passed again. This demonstrates that the continuity test detects
the listener-gap regression; no deliberate fault was applied to production code.

Raw Windows TRX results and Unix baseline/after/negative logs live under ignored
`artifacts/test-results/cr06/`. The temporary linked-source runner, published
binaries and deliberately broken copy live under ignored
`artifacts/analysis/cr06-unix/`. They are not included in the normal build.

To run the permanent focused checks with a .NET 10 SDK:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj -c Release --filter "FullyQualifiedName~ZetlControlPipeTests|FullyQualifiedName~KastnApplicationLifetimeTests|FullyQualifiedName~KastnLifecycleTests"
```

The existing LinuxClipboardTests xUnit1031 warning remains; no new warning was
introduced. Broader validation is recorded with the CR-06 completion entry in
the worklist. The independent VF-01 Board viewport investigation remains open.
