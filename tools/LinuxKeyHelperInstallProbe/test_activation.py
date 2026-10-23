"""Production NativeAOT bootstrap in a rootless chroot with no input devices.

Run with unshare -Urmpf --map-auto. The real fixed-path root-owned socket is
passed as fd 3 to the real daemon under its dedicated staged uid. There is no
logind session in this image: all clients MUST be denied, and no device may open.
"""
import argparse
import ctypes
import os
from pathlib import Path
import re
import shutil
import signal
import socket
import struct
import subprocess
import tempfile
import time
import traceback

parser = argparse.ArgumentParser()
parser.add_argument("--payload", required=True, type=Path)
args = parser.parse_args()
mapping = Path("/proc/self/uid_map").read_text().split()
if os.getuid() != 0 or mapping[:2] == ["0", "0"]:
    raise SystemExit("Run in a rootless user/mount/pid namespace: unshare -Urmpf --map-auto python3 ...")
payload = args.payload.resolve()
native_path = "/usr/libexec/zetl-key-helper/zetl-key-helper"


def copy_library_tree(root, executable):
    libraries = subprocess.check_output(["ldd", str(executable)], text=True)
    for path in re.findall(r"(/[^\s()]+)", libraries):
        source = Path(path)
        if not source.is_file():
            continue
        destination = root / path.lstrip("/")
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, destination)
        destination.chmod(0o755)


def worker(root, uid, gid, stopping_signal, rejected):
    daemon = None
    try:
        os.chroot(root)
        os.chdir("/")
        listener = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        listener.bind("/run/zetl-key-helper/control.sock")
        os.chmod("/run/zetl-key-helper/control.sock", 0o666)
        listener.listen(4)
        daemon = os.fork()
        if daemon == 0:
            descriptor = listener.fileno()
            if descriptor != 3:
                os.dup2(descriptor, 3)
            os.set_inheritable(3, True)
            os.setgid(gid)
            os.setuid(uid)
            # Kernel executable-memory protection complements the unit's MDWE
            # setting. No shell, managed host, writable cwd, or loader env.
            libc = ctypes.CDLL(None)
            if libc.prctl(65, 1, 0, 0, 0) != 0:
                raise RuntimeError("Cannot enable PR_SET_MDWE")
            os.execve(native_path, [native_path], {"LISTEN_PID": str(os.getpid()), "LISTEN_FDS": "1", "PATH": "/usr/bin"})
        time.sleep(0.3)
        exited, status = os.waitpid(daemon, os.WNOHANG)
        if rejected:
            assert exited == daemon and os.waitstatus_to_exitcode(status) == 1, "Untrusted install was not rejected"
            daemon = None
            return
        assert exited == 0, f"Trusted native daemon failed startup: {status}"
        process_uid = next(line.split()[1] for line in Path(f"/proc/{daemon}/status").read_text().splitlines()
                           if line.startswith("Uid:"))
        assert int(process_uid) == uid and uid != 0, "Daemon did not run under its dedicated uid"
        client = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        client.settimeout(2)
        client.connect("/run/zetl-key-helper/control.sock")
        assert struct.unpack("3i", client.getsockopt(socket.SOL_SOCKET, socket.SO_PEERCRED, 12))[1] == 0, \
            "The inherited listener must retain root's credentials for app authentication"
        assert client.recv(1) == b"", "A client was authorized without logind metadata"
        client.close()
        assert os.waitpid(daemon, os.WNOHANG)[0] == 0, "Daemon died while denying client"
        os.kill(daemon, stopping_signal)
        deadline = time.monotonic() + 3
        while time.monotonic() < deadline:
            exited, status = os.waitpid(daemon, os.WNOHANG)
            if exited:
                daemon = None
                assert os.waitstatus_to_exitcode(status) == 0, f"Unclean signal exit: {status}"
                return
            time.sleep(0.01)
        raise RuntimeError("Daemon did not honor its shutdown deadline")
    finally:
        if daemon is not None:
            try:
                os.kill(daemon, signal.SIGKILL)
                os.waitpid(daemon, 0)
            except ProcessLookupError:
                pass


for scenario in ("term", "interrupt", "hangup", "writable-executable", "writable-socket-parent"):
    with tempfile.TemporaryDirectory(prefix="zetl-kh04-activation-") as temporary:
        root = Path(temporary)
        root.chmod(0o755)
        subprocess.run(["bash", str(payload / "install-key-helper.sh"), f"--root={root}"], check=True,
                       stdout=subprocess.DEVNULL)
        copy_library_tree(root, root / native_path.lstrip("/"))
        library_cache = subprocess.check_output(["ldconfig", "-p"], text=True)
        systemd_library = Path(re.search(r"libsystemd\.so\.0[^\n]*=> (\S+)", library_cache)[1])
        copy_library_tree(root, systemd_library)
        destination = root / str(systemd_library).lstrip("/")
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(systemd_library, destination)
        cache = next(Path(path) for path in ("/etc/ld.so.cache", "/var/cache/ldconfig/ld.so.cache") if Path(path).is_file())
        cache_target = root / str(cache).lstrip("/")
        cache_target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(cache, cache_target)
        (root / "run/zetl-key-helper").mkdir(parents=True, mode=0o755)
        if scenario == "writable-executable":
            (root / native_path.lstrip("/")).chmod(0o777)
        if scenario == "writable-socket-parent":
            (root / "run/zetl-key-helper").chmod(0o777)
        proc = root / "proc"
        proc.mkdir()
        subprocess.run(["mount", "-t", "proc", "-o", "nosuid,nodev,noexec,ro", "proc", str(proc)], check=True)
        try:
            account = next(line.split(":") for line in (root / "etc/passwd").read_text().splitlines()
                           if line.startswith("zetl-key-helper:"))
            pid = os.fork()
            if pid == 0:
                try:
                    with (root / "daemon.log").open("w") as log:
                        os.dup2(log.fileno(), 1)
                        os.dup2(log.fileno(), 2)
                        worker(root, int(account[2]), int(account[3]),
                               {"term": signal.SIGTERM, "interrupt": signal.SIGINT,
                                "hangup": signal.SIGHUP}.get(scenario, signal.SIGTERM),
                               scenario.startswith("writable"))
                    os._exit(0)
                except BaseException:
                    traceback.print_exc()
                    os._exit(1)
            _, status = os.waitpid(pid, 0)
            assert os.waitstatus_to_exitcode(status) == 0, (root / "daemon.log").read_text()
            assert not (root / "dev/input").exists()
            print("PASS production bootstrap:", scenario, flush=True)
        finally:
            # Never recursively clean a still-mounted proc filesystem.
            subprocess.run(["umount", str(proc)], check=True)
print("PASS isolated production activation, dedicated uid, MDWE, denial, signal and ownership checks")
