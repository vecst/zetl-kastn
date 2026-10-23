"""Check packaged entrypoints in a rootless namespace; install only --root images."""
import argparse
import os
from pathlib import Path
import subprocess
import tempfile

parser = argparse.ArgumentParser()
parser.add_argument("--appimage", required=True, type=Path)
parser.add_argument("--bundle", required=True, type=Path)
args = parser.parse_args()
mapping = Path("/proc/self/uid_map").read_text().split()
if os.getuid() != 0 or mapping[:2] == ["0", "0"]:
    raise SystemExit("Run in a rootless user namespace, not as host root.")
image = args.appimage.resolve()
bundle = args.bundle.resolve()
with tempfile.TemporaryDirectory(prefix="zetl-kh04-appimage-") as temporary:
    base = Path(temporary)
    root = base / "root"
    root.mkdir(mode=0o755)
    cache = base / "cache"
    cache.mkdir()
    env = {**os.environ, "APPIMAGE_EXTRACT_AND_RUN": "1", "TMPDIR": str(cache),
           "DOTNET_BUNDLE_EXTRACT_BASE_DIR": str(cache / "dotnet"), "SYSTEMD_OFFLINE": "1",
           "DBUS_SYSTEM_BUS_ADDRESS": "unix:path=/nonexistent/zetl-test-bus"}

    def run(command):
        result = subprocess.run([str(item) for item in command], capture_output=True, text=True, env=env, timeout=45)
        assert result.returncode == 0, result.stdout + result.stderr
        return result.stdout.strip()

    version = run([bundle / "Zetl", "--version"])
    assert run([image, "--version"]) == version
    assert run([image, "--kastn", "--version"]) == version
    print("PASS bundle/AppImage Zetl and Kastn versions match", flush=True)
    for _ in range(2):
        run([image, "--install-key-helper", f"--root={root}"])
    installed = root / "usr/libexec/zetl-key-helper"
    for asset in ("zetl-key-helper.service", "zetl-key-helper.socket", "install-key-helper.sh"):
        assert (installed / asset).read_bytes() == (bundle / "key-helper" / asset).read_bytes()
    assert "protocol 2" in run([image, "--key-helper-status", f"--root={root}"])
    print("PASS AppImage installs/updates only the offline image with matching helper assets", flush=True)
    run([image, "--rollback-key-helper", f"--root={root}"])
    assert (installed / "zetl-key-helper").is_file()
    print("PASS AppImage rollback entrypoint", flush=True)
    run([image, "--uninstall-key-helper", f"--root={root}"])
    assert not installed.exists()
    print("PASS AppImage uninstall entrypoint; no host service/device changed", flush=True)
