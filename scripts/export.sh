#!/usr/bin/env bash
# Export GHOSTLINE for macOS (universal, ad-hoc signed), Windows and Linux into build/, zipped
# for download. Usage: scripts/export.sh [path-to-godot-dotnet] (default: godot-net)
set -euo pipefail
cd "$(dirname "$0")/.."
GODOT="${1:-godot-net}"
scripts/sync-content.sh
rm -rf build && mkdir -p build/macos build/windows build/linux build/dist
# One import pass first so every resource and the C# assembly exist before exporting.
"$GODOT" --headless --path godot --import || echo "(import exited non-zero, a known first-run teardown crash; the exports below fail loudly if it mattered)"
"$GODOT" --headless --path godot --export-release "macOS" ../build/macos/GHOSTLINE.zip
"$GODOT" --headless --path godot --export-release "Windows" ../build/windows/GHOSTLINE.exe
"$GODOT" --headless --path godot --export-release "Linux" ../build/linux/GHOSTLINE.x86_64
cp build/macos/GHOSTLINE.zip build/dist/GHOSTLINE-macos.zip
(cd build/windows && zip -qr ../dist/GHOSTLINE-windows.zip .)
(cd build/linux && chmod +x GHOSTLINE.x86_64 && zip -qr ../dist/GHOSTLINE-linux.zip .)
# An export without the game's C# assemblies still "succeeds" with a warning: refuse it.
for z in build/dist/*.zip; do
  unzip -l "$z" | grep -q "Ghostline.dll" || { echo "error: $z has no Ghostline.dll (the .NET export failed)"; exit 1; }
done
ls -la build/dist
