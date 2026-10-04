#!/usr/bin/env bash
# The one check before every commit: build the sim with warnings as errors, run its tests,
# validate the content, and build the Godot project's C#.
set -euo pipefail
cd "$(dirname "$0")/.."
DOTNET="${DOTNET:-dotnet10}"
command -v "$DOTNET" >/dev/null || DOTNET=dotnet
"$DOTNET" build sim/Ghostline.sln -c Release -warnaserror -nologo -v quiet
"$DOTNET" test sim/Ghostline.sln -c Release --no-build -nologo -v quiet
"$DOTNET" run --project sim/Ghostline.Cli -c Release --no-build -- content validate content
"$DOTNET" build godot/Ghostline.csproj -c Debug -warnaserror -nologo -v quiet
