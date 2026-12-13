"""Exercise the real udev daemon's static-node tag pass without host devices.

Run as an ordinary user: python3 test_static_uaccess.py --rule PATH.
Each case uses fresh user, mount and network namespaces. Only /dev/null is
examined, with permission assignments removed and its bind mount read-only.
"""
import argparse
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time


def mount(*args):
    subprocess.run(['mount', *args], check=True)


def child(rule):
    mapping = Path('/proc/self/uid_map').read_text().split()
    if os.getuid() != 0 or mapping[0] != '0' or mapping[1] == '0':
        raise SystemExit('Child requires an unprivileged root-mapped namespace')
    mount('--make-rprivate', '/')
    with tempfile.TemporaryDirectory(prefix='zetl-static-tag-') as directory:
        base = Path(directory)
        rules = base / 'rules'
        empty = base / 'empty'
        rules.mkdir()
        empty.mkdir()
        (rules / '72-test.rules').write_text(rule)
        for target in ['/etc/udev/rules.d', '/usr/lib/udev/rules.d',
                       '/usr/local/lib/udev/rules.d']:
            if Path(target).is_dir():
                mount('--bind', str(rules if target.startswith('/etc') else empty), target)
        mount('-t', 'tmpfs', 'tmpfs', '/run')
        mount('--bind', '/dev/null', '/dev/null')
        mount('-o', 'remount,bind,ro', '/dev/null')
        marker = Path('/run/udev/static_node-tags/uaccess/null')
        with (base / 'daemon.log').open('w+') as log:
            process = subprocess.Popen(['/usr/lib/systemd/systemd-udevd', '--debug'],
                                       stdout=log, stderr=log)
            try:
                time.sleep(2)
                if process.poll() is not None:
                    log.seek(0)
                    raise RuntimeError('Isolated udev did not start:\n' + log.read())
                print('GRANTED' if marker.is_symlink() else 'DENIED', flush=True)
            finally:
                if process.poll() is None:
                    process.terminate()
                process.wait(timeout=5)


parser = argparse.ArgumentParser()
parser.add_argument('--rule', type=Path)
parser.add_argument('--child')
args = parser.parse_args()
if args.child is not None:
    child(args.child)
    raise SystemExit(0)
if os.getuid() == 0 or args.rule is None:
    raise SystemExit('Run as an ordinary user and supply --rule PATH')

# Keep the tag/static-node operations intact while removing all permission
# writes and redirecting the static node from a keyboard injector to /dev/null.
fixed = args.rule.read_text()
fixed = re.sub(r'\b(?:GROUP|MODE):?="[^"]*",\s*', '', fixed)
fixed = fixed.replace('static_node=uinput', 'static_node=null')
old = 'KERNEL=="uinput", TAG-="uaccess", OPTIONS+="static_node=null"\n'
results = {}
for name, rule in [('old', old), ('fixed', fixed)]:
    result = subprocess.run(['unshare', '-Urnm', '--fork', sys.executable,
                             str(Path(__file__).resolve()), '--child', rule],
                            capture_output=True, text=True, timeout=15)
    if result.returncode:
        raise SystemExit(result.stdout + result.stderr)
    results[name] = result.stdout.strip()
    print(f'{name}: {results[name]}')
if results != {'old': 'GRANTED', 'fixed': 'DENIED'}:
    raise SystemExit('Static tag regression result was not as expected')
print('PASS: real udev reproduces the old grant and rejects the corrected rule')
