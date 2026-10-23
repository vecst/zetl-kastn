#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "$0")/.." && pwd)
output=${1:-$root/artifacts/publish/linux-key-helper}
if [ "$(uname -s)" != Linux ] || [ "$(uname -m)" != x86_64 ]; then
    echo "Publish the NativeAOT helper on x86_64 Linux." >&2; exit 1
fi
mkdir -p "$output"
output=$(cd "$output" && pwd)
dotnet publish "$root/Zetl.KeyHelper.Service/Zetl.KeyHelper.Service.csproj" -c Release -r linux-x64 \
    -o "$output" --nologo
mv "$output/Zetl.KeyHelper.Service" "$output/zetl-key-helper"
cp "$root"/packaging/linux/key-helper/* "$output/"
cp "$root/LICENSE" "$output/LICENSE"
chmod 755 "$output/zetl-key-helper" "$output/install-key-helper.sh"
"$output/zetl-key-helper" --version
(
    cd "$output"
    sha256sum zetl-key-helper zetl-key-helper.service zetl-key-helper.socket zetl-key-helper.sysusers \
        zetl-key-helper.modules 72-zetl-key-helper-uinput.rules install-key-helper.sh LICENSE > SHA256SUMS
)
