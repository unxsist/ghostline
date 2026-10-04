#!/usr/bin/env bash
# Copy the authored content (content/) into the Godot project (godot/data/content/) so exports
# pack it. In the editor and dev runs the game reads ../content directly.
set -euo pipefail
cd "$(dirname "$0")/.."
rm -rf godot/data/content
mkdir -p godot/data
cp -r content godot/data/content
