"""Offline installer tests. Run in `unshare -Urm --map-auto`, never as host root.

Only disposable --root images are modified; no system service/device is touched.
The payload must be an actual published NativeAOT helper bundle.
"""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

parser = argparse.ArgumentParser()
parser.add_argument("--payload", required=True, type=Path)
parser.add_argument("--legacy-helper", type=Path, help="An actual protocol-2 or protocol-3 native helper for downgrade coverage")
args = parser.parse_args()
mapping = Path("/proc/self/uid_map").read_text().split()
if os.getuid() != 0 or len(mapping) < 3 or mapping[0] != "0" or mapping[1] == "0":
    raise SystemExit("Run in a disposable rootless user namespace: unshare -Ur --map-auto python3 ...")
payload = args.payload.resolve()
FILES = ["zetl-key-helper", "zetl-key-helper.service", "zetl-key-helper.socket",
         "zetl-key-helper.sysusers", "zetl-key-helper.modules",
         "72-zetl-key-helper-uinput.rules", "install-key-helper.sh", "LICENSE"]


class InstallerTests(unittest.TestCase):
    @unittest.skipUnless(args.legacy_helper, "Pass --legacy-helper for actual prior-protocol rollback coverage")
    def test_protocol_upgrade_can_roll_back_to_the_prior_protocol_with_current_installer(self):
        self.run_installer()
        old = self.active / "zetl-key-helper"
        prior_version = subprocess.check_output([str(args.legacy_helper.resolve()), "--version"], text=True)
        self.assertIn(prior_version.strip(), ["Zetl key helper, protocol 2", "Zetl key helper, protocol 3"])
        old.write_bytes(args.legacy_helper.resolve().read_bytes())
        self.manifest(self.active)
        self.run_installer()
        self.run_installer("--rollback")
        result = subprocess.check_output([str(self.active / "zetl-key-helper"), "--version"], text=True)
        self.assertEqual(prior_version, result)
        self.assertEqual((self.active / "install-key-helper.sh").read_bytes(),
                         (self.bundle / "install-key-helper.sh").read_bytes())
        self.run_installer("--status")
        self.run_installer()

    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="zetl-kh04-install-")
        self.base = Path(self.temporary.name)
        self.root = self.base / "root"
        self.root.mkdir(mode=0o755)
        self.bundle = self.base / "bundle"
        shutil.copytree(payload, self.bundle)
        self.active = self.root / "var/lib/zetl-key-helper"
        self.previous = self.root / "var/lib/zetl-key-helper.previous"

    def tearDown(self):
        self.temporary.cleanup()

    def run_installer(self, *options, succeeds=True):
        result = subprocess.run(["bash", str(self.bundle / "install-key-helper.sh"),
                                 f"--root={self.root}", *options], capture_output=True, text=True, timeout=15,
                                env={**os.environ, "SYSTEMD_OFFLINE": "1",
                                     "DBUS_SYSTEM_BUS_ADDRESS": "unix:path=/nonexistent/zetl-test-bus"})
        self.assertEqual(result.returncode == 0, succeeds, result.stdout + result.stderr)
        return result.stdout + result.stderr

    def manifest(self, directory=None):
        directory = directory or self.bundle
        (directory / "SHA256SUMS").write_text("".join(
            f"{hashlib.sha256((directory / name).read_bytes()).hexdigest()}  {name}\n" for name in FILES))

    def legacy_install(self):
        self.run_installer()
        legacy = self.root / "usr/libexec/zetl-key-helper"
        legacy.parent.mkdir(parents=True, exist_ok=True)
        self.active.rename(legacy)
        service = legacy / "zetl-key-helper.service"
        service.write_text(service.read_text().replace("/var/lib/", "/usr/libexec/"))
        (legacy / "install-key-helper.sh").write_text("#!/bin/bash\n# Old installer writes to /usr/libexec\n")
        self.manifest(legacy)
        shutil.copyfile(service, self.root / "etc/systemd/system/zetl-key-helper.service")
        return legacy

    def test_recovers_shipped_etc_assets_when_an_os_update_removes_usr_payload(self):
        legacy = self.legacy_install()
        shutil.rmtree(self.root / "usr")
        self.run_installer()
        self.assertTrue((self.active / "zetl-key-helper").is_file())
        self.assertFalse(legacy.exists())
        self.assertIn("ExecStart=/var/lib/zetl-key-helper/zetl-key-helper\n",
                      (self.root / "etc/systemd/system/zetl-key-helper.service").read_text())
        self.run_installer("--status")

    def test_persistent_payload_survives_usr_replacement_and_can_be_uninstalled(self):
        self.run_installer()
        (self.root / "usr").mkdir(exist_ok=True)
        shutil.rmtree(self.root / "usr")
        self.run_installer("--status")
        self.run_installer("--uninstall")
        self.assertFalse(self.active.exists())

    def test_customized_orphan_service_is_not_overwritten_during_recovery(self):
        self.run_installer()
        shutil.rmtree(self.active)
        unit = self.root / "etc/systemd/system/zetl-key-helper.service"
        customized = unit.read_text() + "\nEnvironment=CUSTOM=1\n"
        unit.write_text(customized)
        self.run_installer(succeeds=False)
        self.assertEqual(unit.read_text(), customized)
        self.assertFalse(self.active.exists())

    def test_missing_payload_with_known_assets_can_be_uninstalled(self):
        self.legacy_install()
        shutil.rmtree(self.root / "usr")
        self.run_installer("--uninstall")
        self.assertFalse((self.root / "etc/systemd/system/zetl-key-helper.service").exists())

    def test_legacy_update_preserves_previous_release_for_rollback(self):
        legacy = self.legacy_install()
        original = (legacy / "zetl-key-helper").read_bytes()
        self.run_installer("--status")
        (self.bundle / "zetl-key-helper").write_bytes(original + b"new persistent release")
        self.manifest()
        self.run_installer()
        self.assertFalse(legacy.exists())
        self.assertEqual((self.previous / "zetl-key-helper").read_bytes(), original)
        self.run_installer("--rollback")
        self.assertEqual((self.active / "zetl-key-helper").read_bytes(), original)
        self.assertIn("ExecStart=/var/lib/", (self.active / "zetl-key-helper.service").read_text())
        self.assertEqual((self.active / "install-key-helper.sh").read_bytes(),
                         (self.bundle / "install-key-helper.sh").read_bytes())
        self.run_installer("--status")

    def test_legacy_rollback_migrates_both_releases_to_persistent_storage(self):
        legacy = self.legacy_install()
        old = legacy.with_name("zetl-key-helper.previous")
        shutil.copytree(legacy, old)
        original = (old / "zetl-key-helper").read_bytes()
        (old / "zetl-key-helper").write_bytes(original + b"previous release")
        self.manifest(old)
        self.run_installer("--rollback")
        self.assertEqual((self.active / "zetl-key-helper").read_bytes(), original + b"previous release")
        self.assertEqual((self.previous / "zetl-key-helper").read_bytes(), original)
        self.assertFalse(legacy.exists())
        self.assertFalse(old.exists())
        self.run_installer("--status")

    def test_failed_legacy_update_restores_a_working_persistent_release(self):
        legacy = self.legacy_install()
        original = (legacy / "zetl-key-helper").read_bytes()
        (self.bundle / "zetl-key-helper.modules").write_text("uinput\n# updated fixture\n")
        self.manifest()
        destination = self.root / "etc/modules-load.d/zetl-key-helper.conf"
        subprocess.run(["mount", "--bind", str(destination), str(destination)], check=True)
        try:
            subprocess.run(["mount", "-o", "remount,bind,ro", str(destination)], check=True)
            self.run_installer(succeeds=False)
        finally:
            subprocess.run(["umount", str(destination)], check=True)
        self.assertEqual((self.active / "zetl-key-helper").read_bytes(), original)
        self.assertTrue(legacy.exists())
        self.assertIn("ExecStart=/var/lib/",
                      (self.root / "etc/systemd/system/zetl-key-helper.service").read_text())
        self.run_installer("--status")
        self.run_installer()
        self.assertFalse(legacy.exists())

    def test_install_owns_files_and_creates_only_a_locked_service_account(self):
        self.run_installer()
        for name in FILES:
            file = self.active / name
            self.assertEqual(file.stat().st_uid, 0)
            self.assertEqual(file.stat().st_mode & 0o777,
                             0o755 if name in ("zetl-key-helper", "install-key-helper.sh") else 0o644)
        self.assertTrue((self.root / "etc/systemd/system/sockets.target.wants/zetl-key-helper.socket").is_symlink())
        account = next(line.split(":") for line in (self.root / "etc/passwd").read_text().splitlines()
                       if line.startswith("zetl-key-helper:"))
        self.assertTrue(0 < int(account[2]) < 1000)
        self.assertEqual(account[5:], ["/nonexistent", "/usr/sbin/nologin"])
        shadow = (self.root / "etc/shadow").read_text()
        self.assertIn("zetl-key-helper:!", shadow)
        self.assertFalse((self.root / "dev/uinput").exists())
        self.run_installer("--status")

    def test_update_and_rollback_restore_exact_previous_payload(self):
        original = (self.bundle / "zetl-key-helper").read_bytes()
        self.run_installer()
        updated = original + b"\nZetl packaging update fixture\n"
        (self.bundle / "zetl-key-helper").write_bytes(updated)
        self.manifest()
        self.run_installer()
        self.assertEqual((self.active / "zetl-key-helper").read_bytes(), updated)
        self.assertEqual((self.previous / "zetl-key-helper").read_bytes(), original)
        self.run_installer("--rollback")
        self.assertEqual((self.active / "zetl-key-helper").read_bytes(), original)
        self.assertEqual((self.previous / "zetl-key-helper").read_bytes(), updated)

    def test_tampered_payload_cannot_replace_an_installation(self):
        self.run_installer()
        before = (self.active / "SHA256SUMS").read_bytes()
        (self.bundle / "zetl-key-helper.service").write_text("tampered")
        self.run_installer(succeeds=False)
        self.assertEqual((self.active / "SHA256SUMS").read_bytes(), before)
        self.assertFalse((self.root / "var/lib/.zetl-key-helper-install-lock").exists())

    def test_failure_after_swap_restores_assets_and_previous_rollback_history(self):
        self.run_installer()
        original = (self.active / "zetl-key-helper").read_bytes()
        (self.bundle / "zetl-key-helper").write_bytes(original + b"second version")
        self.manifest()
        self.run_installer()
        good = (self.active / "SHA256SUMS").read_bytes()
        (self.bundle / "zetl-key-helper.modules").write_text("uinput\n# changed update fixture\n")
        self.manifest()
        destination = self.root / "etc/modules-load.d/zetl-key-helper.conf"
        subprocess.run(["mount", "--bind", str(destination), str(destination)], check=True)
        try:
            subprocess.run(["mount", "-o", "remount,bind,ro", str(destination)], check=True)
            failure = self.run_installer(succeeds=False)
        finally:
            subprocess.run(["umount", str(destination)], check=True)
        self.assertEqual((self.active / "SHA256SUMS").read_bytes(), good)
        self.assertTrue(self.previous.exists(), failure)
        self.assertEqual((self.previous / "zetl-key-helper").read_bytes(), original)
        self.assertEqual((self.root / "etc/sysusers.d/zetl-key-helper.conf").read_bytes(),
                         (self.active / "zetl-key-helper.sysusers").read_bytes())

    def test_incomplete_manifest_cannot_skip_hashing_the_executable(self):
        manifest = (self.bundle / "SHA256SUMS").read_text().splitlines()
        (self.bundle / "SHA256SUMS").write_text("\n".join(manifest[1:]) + "\n")
        self.assertIn("exactly", self.run_installer(succeeds=False))
        self.assertFalse(self.active.exists())

    def test_destination_symlink_never_writes_outside_image(self):
        outside = self.base / "outside"
        outside.mkdir()
        (self.root / "var").mkdir()
        (self.root / "var/lib").symlink_to(outside)
        self.run_installer(succeeds=False)
        self.assertEqual(list(outside.iterdir()), [])

    def test_unprivileged_writable_parent_is_refused(self):
        (self.root / "var/lib").mkdir(parents=True)
        (self.root / "var/lib").chmod(0o777)
        self.run_installer(succeeds=False)
        self.assertFalse(self.active.exists())

    def test_source_symlink_is_not_promoted_into_the_system_install(self):
        native = self.bundle / "zetl-key-helper"
        renamed = self.base / "native"
        native.rename(renamed)
        native.symlink_to(renamed)
        self.run_installer(succeeds=False)
        self.assertFalse(self.active.exists())

    def test_uninstall_retains_notes_and_account_and_is_repeatable(self):
        self.run_installer()
        notes = self.root / "home/test/.config/Zetl/state.json"
        notes.parent.mkdir(parents=True)
        notes.write_text("personal notes")
        self.run_installer("--uninstall")
        self.assertFalse(self.active.exists())
        self.assertFalse((self.root / "etc/systemd/system/zetl-key-helper.service").exists())
        self.assertEqual(notes.read_text(), "personal notes")
        self.assertIn("zetl-key-helper:", (self.root / "etc/passwd").read_text())
        self.run_installer("--uninstall")

    def test_preexisting_login_account_is_not_used_as_the_helper(self):
        (self.root / "etc").mkdir()
        account = "zetl-key-helper:x:1000:1000:Human:/home/human:/bin/sh\n"
        (self.root / "etc/passwd").write_text(account)
        self.run_installer(succeeds=False)
        self.assertEqual((self.root / "etc/passwd").read_text(), account)
        self.assertFalse(self.active.exists())

    def test_unmanaged_install_directory_is_not_deleted(self):
        self.active.mkdir(parents=True)
        important = self.active / "unrelated-file"
        important.write_text("keep")
        self.run_installer("--uninstall", succeeds=False)
        self.assertEqual(important.read_text(), "keep")

    def test_unmanaged_unit_without_an_install_manifest_is_not_overwritten(self):
        units = self.root / "etc/systemd/system"
        units.mkdir(parents=True)
        unit = units / "zetl-key-helper.service"
        unit.write_text("custom unrelated service")
        self.run_installer(succeeds=False)
        self.assertEqual(unit.read_text(), "custom unrelated service")

    def test_systemd_verifies_the_installed_socket_and_service(self):
        self.run_installer()
        units = self.root / "etc/systemd/system"
        for target in ("sysinit.target", "basic.target", "shutdown.target"):
            (units / target).write_text("[Unit]\nDescription=Offline test target\nDefaultDependencies=no\n")
        result = subprocess.run(["systemd-analyze", f"--root={self.root}", "--man=no", "verify",
                                 "zetl-key-helper.socket", "zetl-key-helper.service"],
                                capture_output=True, text=True, timeout=10)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


unittest.main(argv=["installer-tests"], verbosity=2)
