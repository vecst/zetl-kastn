#!/usr/bin/env bash
# Installs only the system helper. The desktop app always runs as its user.
# --root=DIR builds/tests an offline image without touching host services/devices.
set -euo pipefail
PATH=/usr/sbin:/usr/bin:/sbin:/bin
export PATH
bundle=$(cd "$(dirname "$0")" && pwd -P)
target=/
offline=0
action=install
for arg in "$@"; do
    case "$arg" in
        --root=*) target=${arg#--root=}; offline=1 ;;
        --rollback) action=rollback ;;
        --uninstall) action=uninstall ;;
        --status) action=status ;;
        -h|--help) echo "Usage: $0 [--rollback|--uninstall|--status] [--root=OFFLINE_IMAGE]"; exit 0 ;;
        *) echo "Unknown option: $arg" >&2; exit 2 ;;
    esac
done
die() { echo "$*" >&2; exit 1; }
if [ "$offline" = 1 ]; then
    [[ "$target" = /* && "$target" != / ]] || die "--root must name an absolute offline image directory, not /."
    [ -d "$target" ] || die "Create the offline image directory first."
    target=$(cd "$target" && pwd -P)
fi
prefix=${target%/}
# Manual installations must survive distributions that replace /usr on update.
storage=$prefix/var/lib
active=$storage/zetl-key-helper
previous=$storage/zetl-key-helper.previous
legacy=$prefix/usr/libexec/zetl-key-helper
legacy_previous=$prefix/usr/libexec/zetl-key-helper.previous
units=$prefix/etc/systemd/system
rule=$prefix/etc/udev/rules.d/72-zetl-key-helper-uinput.rules
sysusers=$prefix/etc/sysusers.d/zetl-key-helper.conf
modules=$prefix/etc/modules-load.d/zetl-key-helper.conf
if [ "$action" = status ]; then
    if [ ! -d "$active" ] && [ -d "$legacy" ]; then active=$legacy; fi
    [ -f "$active/SHA256SUMS" ] || die "The system key helper is not installed."
    (cd "$active" && sha256sum --check --status SHA256SUMS) || die "The installed helper differs from its manifest."
    "$active/zetl-key-helper" --version
    if [ "$offline" = 0 ]; then systemctl --no-pager status zetl-key-helper.socket zetl-key-helper.service; fi
    exit 0
fi
[ "$(id -u)" = 0 ] || die "Install the system helper with sudo. Do not run the Zetl desktop app as root."
for command in stat install sha256sum systemd-sysusers readelf cmp; do
    command -v "$command" >/dev/null || die "Missing installer prerequisite: $command"
done
if [ "$offline" = 0 ]; then
    for command in systemctl udevadm modprobe setfacl getfacl getent; do
        command -v "$command" >/dev/null || die "Missing installer prerequisite: $command (setfacl is in the acl package)."
    done
    [ -d /run/systemd/system ] || die "This helper requires systemd and logind."
fi

# Check every destination component from the image's root, never following a
# symlink or writing through an unprivileged/writable parent directory.
safe_directory() {
    local path=$1 mode
    if [ "$path" != "$target" ] && [ "$path" != "$prefix" ]; then safe_directory "$(dirname "$path")"; fi
    [ ! -L "$path" ] || die "Refusing symlink destination: $path"
    if [ ! -e "$path" ]; then install -d -o 0 -g 0 -m 755 "$path"; fi
    [ -d "$path" ] && [ "$(stat -c %u "$path")" = 0 ] || die "Destination must be a root-owned directory: $path"
    mode=$(stat -c %a "$path")
    (( (8#$mode & 8#22) == 0 )) || die "Destination is writable by another account: $path"
}
safe_file() {
    [ ! -L "$1" ] || die "Refusing symlink destination: $1"
    if [ -e "$1" ]; then
        [ -f "$1" ] && [ "$(stat -c %u "$1")" = 0 ] || die "Refusing unmanaged destination: $1"
    fi
}
for directory in "$storage" "$units" "$(dirname "$rule")" "$(dirname "$sysusers")" "$(dirname "$modules")"; do
    safe_directory "$directory"
done
for file in "$units/zetl-key-helper.socket" "$units/zetl-key-helper.service" "$rule" "$sysusers" "$modules"; do safe_file "$file"; done
for directory in "$active" "$previous" "$legacy" "$legacy_previous"; do
    if [ -e "$directory" ] || [ -L "$directory" ]; then
        safe_directory "$directory"
        [ -f "$directory/SHA256SUMS" ] && [ ! -L "$directory/SHA256SUMS" ] || die "Refusing unmanaged install directory: $directory"
    fi
done
# A replaced /usr can leave only our /etc assets behind. Recover only exact
# shipped assets, never overwrite an unrelated/customized service or rule.
if [ ! -d "$active" ] && [ ! -d "$previous" ] && [ ! -d "$legacy" ]; then
    for file in "$units/zetl-key-helper.socket" "$units/zetl-key-helper.service" "$rule" "$sysusers" "$modules"; do
        [ -e "$file" ] || continue
        case "$file" in
            "$rule") source_asset=72-zetl-key-helper-uinput.rules ;;
            "$sysusers") source_asset=zetl-key-helper.sysusers ;;
            "$modules") source_asset=zetl-key-helper.modules ;;
            *) source_asset=$(basename "$file") ;;
        esac
        if [ "$source_asset" = zetl-key-helper.service ]; then
            cmp -s "$file" "$bundle/$source_asset" \
                || cmp -s "$file" <(sed 's#/var/lib/zetl-key-helper/#/usr/libexec/zetl-key-helper/#g' "$bundle/$source_asset") \
                || die "Existing helper assets have no matching install manifest: $file"
        else
            cmp -s "$file" "$bundle/$source_asset" \
                || die "Existing helper assets have no matching install manifest: $file"
        fi
    done
fi
lock=$storage/.zetl-key-helper-install-lock
mkdir -m 700 "$lock" 2>/dev/null || die "Another helper installation is in progress (lock: $lock)."
staging=
swapped=0
complete=0
had_previous=0
socket_enabled=0
socket_running=0
service_running=0
uaccess_marker_removed=0
stop_helper() {
    if [ "$offline" = 0 ]; then
        for unit in zetl-key-helper.socket zetl-key-helper.service; do
            if [ "$(systemctl show --value -p LoadState "$unit")" != not-found ]; then systemctl stop "$unit"; fi
        done
    fi
}
copy_asset() {
    local source_hash destination_hash
    # Unchanged, correctly owned assets need no write. This also lets recovery
    # retain a prior read-only file if a replacement failed at that destination.
    if [ -f "$2" ] && [ "$(stat -c '%u:%g:%a' "$2")" = 0:0:644 ]; then
        source_hash=$(sha256sum "$1")
        destination_hash=$(sha256sum "$2")
        # A bare return can propagate the failure that entered the EXIT trap.
        if [ "${source_hash%% *}" = "${destination_hash%% *}" ]; then return 0; fi
    fi
    install -o 0 -g 0 -m 644 "$1" "$2"
}
deploy_assets() {
    copy_asset "$active/zetl-key-helper.socket" "$units/zetl-key-helper.socket"
    copy_asset "$active/zetl-key-helper.service" "$units/zetl-key-helper.service"
    copy_asset "$active/72-zetl-key-helper-uinput.rules" "$rule"
    copy_asset "$active/zetl-key-helper.sysusers" "$sysusers"
    copy_asset "$active/zetl-key-helper.modules" "$modules"
    if [ "$offline" = 0 ] && command -v selinuxenabled >/dev/null && selinuxenabled; then
        command -v restorecon >/dev/null || die "Missing installer prerequisite: restorecon (SELinux is enabled)."
        # Staging/renaming retains the staging file's context. Respect the
        # administrator's persistent file-context policy at the final paths,
        # including when restoring a previous helper after a failed update.
        restorecon -R "$active"
        restorecon "$units/zetl-key-helper.socket" "$units/zetl-key-helper.service" "$rule" "$sysusers" "$modules"
    fi
}
remove_assets() {
    rm -f "$units/zetl-key-helper.socket" "$units/zetl-key-helper.service" "$rule" "$sysusers" "$modules" \
        "$units/sockets.target.wants/zetl-key-helper.socket"
}
cleanup() {
    local result=$?
    trap - EXIT
    if [ "$result" != 0 ] && [ "$swapped" = 1 ] && [ "$complete" = 0 ]; then
        echo "Helper installation failed; restoring the prior installation." >&2
        stop_helper || true
        rm -rf "$active"
        if [ "$had_previous" = 1 ]; then mv "$previous" "$active"; deploy_assets; else remove_assets; fi
        if [ "$offline" = 0 ]; then
            systemctl daemon-reload || true
            udevadm control --reload-rules || true
            if [ -f "$lock/uinput.acl" ]; then setfacl -P --restore="$lock/uinput.acl" || true; fi
            if [ "$uaccess_marker_removed" = 1 ]; then
                ln -s /dev/uinput /run/udev/static_node-tags/uaccess/uinput || true
            fi
            if [ "$socket_enabled" = 1 ]; then systemctl enable zetl-key-helper.socket || true;
            elif [ -f "$units/zetl-key-helper.socket" ]; then systemctl disable zetl-key-helper.socket || true; fi
            if [ "$socket_running" = 1 ]; then systemctl start zetl-key-helper.socket || true; fi
            if [ "$service_running" = 1 ]; then systemctl start zetl-key-helper.service || true; fi
        fi
    fi
    if [ "$result" != 0 ] && [ "$complete" = 0 ] && [ -d "$lock/previous" ] && [ ! -e "$previous" ]; then
        mv "$lock/previous" "$previous"
    fi
    [ -z "$staging" ] || rm -rf "$staging"
    rm -rf "$lock/previous"
    rm -rf "$lock/import"
    rm -f "$lock/uinput.acl"
    rmdir "$lock"
    exit "$result"
}
trap cleanup EXIT
trap 'exit 1' INT TERM
if [ "$offline" = 0 ]; then
    systemctl is-enabled --quiet zetl-key-helper.socket && socket_enabled=1 || true
    systemctl is-active --quiet zetl-key-helper.socket && socket_running=1 || true
    systemctl is-active --quiet zetl-key-helper.service && service_running=1 || true
    if [ -e /dev/uinput ]; then getfacl --absolute-names --numeric /dev/uinput > "$lock/uinput.acl"; fi
fi

if [ "$action" = uninstall ]; then
    stop_helper
    if [ "$offline" = 0 ] && [ -f "$units/zetl-key-helper.socket" ]; then systemctl disable zetl-key-helper.socket; fi
    remove_assets
    rm -rf "$active" "$previous" "$legacy" "$legacy_previous"
    if [ "$offline" = 0 ]; then systemctl daemon-reload; udevadm control --reload-rules; fi
    complete=1
    echo "Removed the system helper. Notes, desktop apps, and user groups were not changed."
    echo "The locked service account is retained so its uid is not reused."
    exit 0
fi

source_dir=$bundle
if [ "$action" = rollback ]; then
    source_dir=$previous
    if [ ! -d "$source_dir" ]; then source_dir=$legacy_previous; fi
    [ -d "$source_dir" ] || die "No previous helper is available for rollback."
fi
files=(zetl-key-helper zetl-key-helper.service zetl-key-helper.socket zetl-key-helper.sysusers
       zetl-key-helper.modules 72-zetl-key-helper-uinput.rules install-key-helper.sh LICENSE SHA256SUMS)
for file in "${files[@]}"; do
    [ -f "$source_dir/$file" ] && [ ! -L "$source_dir/$file" ] || die "Missing or symlinked helper payload: $file"
done
expected=$(printf '%s\n' "${files[@]:0:8}" | sort)
listed=$(sed -nE 's/^[0-9a-f]{64}  ([a-zA-Z0-9_.-]+)$/\1/p' "$source_dir/SHA256SUMS" | sort)
[ "$listed" = "$expected" ] || die "The helper manifest must cover exactly the eight shipped payload files."
(cd "$source_dir" && sha256sum --check --strict --status SHA256SUMS) || die "The helper payload does not match SHA256SUMS."
dynamic=$(readelf -d "$source_dir/zetl-key-helper")
[[ "$dynamic" != *RPATH* && "$dynamic" != *RUNPATH* ]] || die "The helper must not contain a custom library search path."
while IFS= read -r library; do
    case "$library" in libc.so.6|libm.so.6|ld-linux-x86-64.so.2) ;;
        *) die "Unexpected native dependency: $library" ;;
    esac
done < <(printf '%s\n' "$dynamic" | sed -n 's/.*Shared library: \[\(.*\)\].*/\1/p')
staging=$(mktemp -d "$storage/.zetl-key-helper-staging.XXXXXX")
chmod 755 "$staging"
for file in "${files[@]}"; do install -o 0 -g 0 -m 644 "$source_dir/$file" "$staging/$file"; done
# Roll back the helper release, retaining this installer's migration/recovery
# support so the next update cannot put the executable back under /usr.
install -o 0 -g 0 -m 644 "$bundle/install-key-helper.sh" "$staging/install-key-helper.sh"
sed -i 's#/usr/libexec/zetl-key-helper/#/var/lib/zetl-key-helper/#g' "$staging/zetl-key-helper.service"
(cd "$staging" && sha256sum "${files[@]:0:8}" > SHA256SUMS)
chmod 755 "$staging/zetl-key-helper" "$staging/install-key-helper.sh"
case "$action:$("$staging/zetl-key-helper" --version)" in
    'install:Zetl key helper, protocol 4'|'rollback:Zetl key helper, protocol 4'|'rollback:Zetl key helper, protocol 3'|'rollback:Zetl key helper, protocol 2') ;;
    *) die "This installer needs the bundled protocol-4 native helper." ;;
esac
read_account() {
    if [ "$offline" = 1 ]; then awk -F: '$1 == "zetl-key-helper" { print }' "$prefix/etc/passwd" 2>/dev/null || true;
    else getent passwd zetl-key-helper || true; fi
}
check_account() {
    local name password account_uid account_gid description account_home account_shell
    IFS=: read -r name password account_uid account_gid description account_home account_shell <<< "$1"
    [[ "$account_uid" =~ ^[0-9]+$ ]] && (( account_uid > 0 && account_uid < 1000 )) \
        && [ "$account_home" = /nonexistent ] || die "The helper account must be a dedicated system account with no home."
    case "$account_shell" in /usr/sbin/nologin|/sbin/nologin|/bin/false) ;; *) die "The helper account must not have a login shell." ;; esac
}
account=$(read_account)
if [ -n "$account" ]; then check_account "$account"; fi
# Preserve the prior release and rollback history when moving a live legacy
# install out of /usr. The old directories stay intact until the new install
# succeeds. Normalize the copied unit and its manifest for the persistent path.
import_legacy() {
    local source=$1 destination=$2
    [ ! -d "$destination" ] && [ -d "$source" ] || return 0
    (cd "$source" && sha256sum --check --strict --status SHA256SUMS) \
        || die "The legacy helper differs from its manifest: $source"
    cp -a "$source" "$lock/import"
    install -o 0 -g 0 -m 755 "$bundle/install-key-helper.sh" "$lock/import/install-key-helper.sh"
    sed -i 's#/usr/libexec/zetl-key-helper/#/var/lib/zetl-key-helper/#g' "$lock/import/zetl-key-helper.service"
    (cd "$lock/import" && sha256sum "${files[@]:0:8}" > SHA256SUMS)
    mv "$lock/import" "$destination"
}
import_legacy "$legacy" "$active"
import_legacy "$legacy_previous" "$previous"
stop_helper
if [ -d "$previous" ]; then mv "$previous" "$lock/previous"; fi
if [ -d "$active" ]; then mv "$active" "$previous"; had_previous=1; fi
swapped=1
mv "$staging" "$active"
staging=
deploy_assets
if [ "$offline" = 1 ]; then
    systemd-sysusers --root="$target"
else
    systemd-sysusers "$sysusers"
fi
check_account "$(read_account)"
if [ "$offline" = 1 ]; then
    safe_directory "$units/sockets.target.wants"
    ln -sfn /etc/systemd/system/zetl-key-helper.socket "$units/sockets.target.wants/zetl-key-helper.socket"
    echo "Staged helper into $target; no host services or device permissions were changed."
else
    modprobe uinput
    udevadm control --reload-rules
    udevadm trigger --action=change /sys/class/misc/uinput
    udevadm settle --timeout=5
    # Earlier shipped rules put TAG-= and static_node on one line. systemd 255
    # interprets that as a static uaccess grant, which logind reapplies at login.
    # Remove only the exact generated symlink; never follow or replace a custom
    # file/target. The corrected rule keeps it absent on subsequent boots.
    uaccess_marker=/run/udev/static_node-tags/uaccess/uinput
    if [ -L "$uaccess_marker" ]; then
        [ "$(readlink "$uaccess_marker")" = /dev/uinput ] || die "Unexpected uinput uaccess marker target."
        rm -- "$uaccess_marker"
        uaccess_marker_removed=1
    elif [ -e "$uaccess_marker" ]; then
        die "Unexpected non-symlink uinput uaccess marker."
    fi
    # Existing named ACLs can outlive their rule. chmod/udev changes the ACL mask,
    # not the underlying group entry, so merely removing the mask with -b can
    # turn mode 0660 into 0600. Replace the ACL with the intended base entries.
    setfacl --set=u::rw-,g::rw-,o::--- /dev/uinput
    [ "$(stat -c '%U:%G:%a' /dev/uinput)" = root:zetl-key-helper:660 ] || die "The uinput permission rule did not take effect."
    systemctl daemon-reload
    systemctl enable --now zetl-key-helper.socket
    systemctl start zetl-key-helper.service
    systemctl is-active --quiet zetl-key-helper.socket zetl-key-helper.service
    echo "Installed the system helper. Start Zetl as your normal desktop user."
    echo "After testing shortcuts, follow the setup guide to remove legacy input-group access and restart."
fi
complete=1
# These paths were checked above and are no longer referenced by the service.
rm -rf "$legacy" "$legacy_previous"
