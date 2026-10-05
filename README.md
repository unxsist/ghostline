# GHOSTLINE

*You have no body. You have until dawn.*

A top-down pixel-art immersive sim. You're an augmented agent sent into a vertical arcology to kill
a waking AI before dawn. At 22:03 you're shot dead, every loop. The AI catches your mind in the
implant mesh, and until 05:00 you hop between the arcology's residents and machines to find out who
betrayed you. Then the AI wakes, and the night starts over. Only you and the AI remember.

A love letter to Deus Ex, with Dungeon Keeper's possession, Black & White's learning creature and
Medal of Honor's set pieces. Godot 4.7 (.NET), everything made in code: art, sound, words.

**The look:** painted isometric pixel art, in the tradition of Syndicate and Crusader with Hotline
Miami's readability. The arcology is real 3D, built in code from the same map the sim walks on, seen
in true 2:1 isometric like a dollhouse (the walls in front of each room cut away), painted in flat
colour with the light painted on, every silhouette outlined. Each area has its own colour, each role
its own uniform: guards red, staff blue, executives white. When you aim a hop the world drops into
the implant mesh: dark, edges in cyan, every mind a node.

## Play the latest build

Every push to `main` builds macOS, Windows and Linux: see the **latest** release on GitHub.

- **macOS** (universal: Apple Silicon and Intel): unzip, then once in Terminal:
  `xattr -cr GHOSTLINE.app` (the app is ad-hoc signed, not notarised), then open it.
- **Windows**: unzip and run `GHOSTLINE.exe` (SmartScreen: More info → Run anyway).
- **Linux**: unzip and run `./GHOSTLINE.x86_64`.

## Controls

Keyboard and mouse or a gamepad:
- WASD / left stick: move your host. Mouse / right stick: aim. Click / F / RT: attack (armed hosts
  shoot, anyone else punches). Shift / LT: sneak.
- Space / right mouse / X: hop into someone you can see (time slows to a crawl while you choose).
- E / A: use a terminal. R / Back: start the night over. Esc / Start: pause and controls.
- Tab / Y your host's mind, M / RB the camera mesh, C / R3 the case board, T / LB wait.
- F11 or Alt+Enter toggles fullscreen; F3 shows the frame rate.

## Build it yourself

```bash
scripts/check.sh                 # sim build + tests + content validation + Godot C# build
godot-net --path godot           # run the game (Godot 4.7.2 .NET)
scripts/export.sh                # export all three platforms into build/dist
```

The design and its decisions: [docs/DESIGN.md](docs/DESIGN.md). The story bible:
[docs/writing/BIBLE.md](docs/writing/BIBLE.md).

## Layout

```
sim/      plain .NET 10: the deterministic night (Ghostline.Sim), basics (Ghostline.Core),
          the `ghl` CLI, tests
content/  the authored world as JSONC: floors, residents, terminals, facts, the AI's lines
godot/    the Godot project (C#): src/Look (the painted look, the stage, props and people built in code),
          src/View (the pixel viewport, camera, marks), src/Game (session, input, sound), src/Ui
scripts/  check, export, content sync
```
