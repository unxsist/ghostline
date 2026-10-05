#!/usr/bin/env bash
# Export GHOSTLINE for macOS (universal, ad-hoc signed), Windows and Linux into build/, zipped
# for download. Usage: scripts/export.sh [path-to-godot-dotnet] (default: godot-net)
set -euo pipefail
cd "$(dirname "$0")/.."
GODOT="${1:-godot-net}"

# Godot's built-in macOS signer writes the DER entitlements blob in a shape macOS can't parse
# (no 0x70 wrapper, padded lengths, TRUE as 01, unsorted keys), so the kernel refuses the app at
# launch ("can't be opened"). rcodesign re-signs the bundle with a correct one.
RCODESIGN_VERSION=0.29.0
RCODESIGN_SHA256=dbe85cedd8ee4217b64e9a0e4c2aef92ab8bcaaa41f20bde99781ff02e600002
rcodesign_bin() {
  local dir="${XDG_CACHE_HOME:-$HOME/.cache}/ghostline/rcodesign-$RCODESIGN_VERSION"
  local name="apple-codesign-$RCODESIGN_VERSION-x86_64-unknown-linux-musl"
  if [[ ! -x "$dir/rcodesign" ]]; then
    mkdir -p "$dir"
    curl -fsSL -o "$dir/rcodesign.tar.gz" \
      "https://github.com/indygreg/apple-platform-rs/releases/download/apple-codesign%2F$RCODESIGN_VERSION/$name.tar.gz"
    echo "$RCODESIGN_SHA256  $dir/rcodesign.tar.gz" | sha256sum -c - >/dev/null
    tar -xzf "$dir/rcodesign.tar.gz" -C "$dir" --strip-components=1 "$name/rcodesign"
    rm "$dir/rcodesign.tar.gz"
  fi
  echo "$dir/rcodesign"
}
RCODESIGN="${RCODESIGN:-$(rcodesign_bin)}"

scripts/sync-content.sh
rm -rf build && mkdir -p build/macos build/windows build/linux build/dist
# One import pass first so every resource and the C# assembly exist before exporting.
"$GODOT" --headless --path godot --import || echo "(import exited non-zero, a known first-run teardown crash; the exports below fail loudly if it mattered)"
"$GODOT" --headless --path godot --export-release "macOS" ../build/macos/GHOSTLINE.zip
"$GODOT" --headless --path godot --export-release "Windows" ../build/windows/GHOSTLINE.exe
"$GODOT" --headless --path godot --export-release "Linux" ../build/linux/GHOSTLINE.x86_64

# Re-sign the macOS bundle (keeping Godot's settings: ad-hoc, hardened runtime, the .NET JIT
# entitlements), and refuse to ship a main binary whose signature doesn't parse.
(cd build/macos && unzip -q GHOSTLINE.zip && rm GHOSTLINE.zip)
"$RCODESIGN" sign build/macos/GHOSTLINE.app >build/macos/sign.log 2>&1 || { cat build/macos/sign.log; exit 1; }
"$RCODESIGN" print-signature-info build/macos/GHOSTLINE.app/Contents/MacOS/GHOSTLINE >/dev/null \
  || { echo "error: the macOS app's code signature doesn't parse"; exit 1; }
(cd build/macos && zip -qry ../dist/GHOSTLINE-macos.zip GHOSTLINE.app)
(cd build/windows && zip -qr ../dist/GHOSTLINE-windows.zip .)
(cd build/linux && chmod +x GHOSTLINE.x86_64 && zip -qr ../dist/GHOSTLINE-linux.zip .)
# An export without the game's C# assemblies still "succeeds" with a warning: refuse it.
for z in build/dist/*.zip; do
  unzip -Z1 "$z" | grep "Ghostline.dll" >/dev/null || { echo "error: $z has no Ghostline.dll (the .NET export failed)"; exit 1; }
done
ls -la build/dist
