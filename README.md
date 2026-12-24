# GHOSTLINE

*You have no body. You have until dawn.*

![The lobby of Floor 99, a minute after you were shot](docs/img/lobby.png)

A top-down pixel-art immersive sim. You're an augmented agent sent into a vertical arcology to kill
a waking AI before dawn. At 22:03 you're shot dead, every loop. The AI catches your mind in the
implant mesh, and until 05:00 you hop between the arcology's residents and machines to find out who
betrayed you. Then the AI wakes, and the night starts over. Only you and the AI remember.

Inspired by the PC games of around 2000: the many routes of Deus Ex, the possession of Dungeon Keeper, the
learning creature of Black & White and the set pieces of Medal of Honor. Godot 4.7 (.NET). There are no
picture, sound or font files: everything you see and hear is made in code.

**The look:** painted isometric pixel art, in the tradition of Syndicate and Crusader with Hotline
Miami's readability. The arcology is real 3D, built in code from the same map the sim walks on, seen
in true 2:1 isometric like a dollhouse (the walls in front of each room cut away), painted in flat
colour with the light painted on, every silhouette outlined. Each area has its own colour, each role
its own uniform: guards red, staff blue, executives white. When you aim a hop the world drops into
the implant mesh: dark, edges in cyan, every mind a node.

## What it is trying to be

One arcology you replay night after night. Everybody in it has a schedule, a job and a secret, and you use
them: walk as the receptionist to be let through, as a guard to carry a gun. Nothing you own gets stronger;
only what you know carries over, and the AI learns from how you treat people. The full plan is a tower of
about ten floors with some forty people. The design is in [docs/DESIGN.md](docs/DESIGN.md), with the
decisions and why they were made.

## How it grew

**4 October 2026: a night that repeats.** First the simulation, without pictures: schedules, possession,
suspicion, the loop. Then a flat 2D view with sprites drawn in code.

**5 October: real 3D, drawn as pixels.** The sprites looked generic, so the floor was rebuilt as low-poly 3D
and rendered at a low resolution, with modern light.

![Dark 3D pixel art, seen from above](docs/img/3d-pixels.png)

**5 October: people and sound.** Skinned figures with an animation rig in code, and a score that follows the
alert, synthesised when the game starts.

**5 October: sharp, fast and loud.** The first build was blurry, slow and unclear. The camera went straight,
light came in hard steps, hosts got faster, and there was shooting, with a second of slow time to jump out of
a dying body.

![The straight-on camera with banded light](docs/img/straight.png)

**5 October: painted isometric.** Still hard to read. After trying three styles side by side it became what
it is now: flat colour, light painted on, a colour for each area and each role.

![The security room in the painted look](docs/img/security.png)

## What works, and what doesn't yet

Works: Floor 99 with fifteen people and their nights, hopping, cameras and terminals, guards who fight, the
case board, and several routes to the footage of your own death. Tests play those routes from start to
finish, and the game can play its own demo.

Not there yet: the other floors, the gala and the blackout, drones and turrets, and the endings. It is an
early demo, last worked on in October 2026.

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

## Credits and licence

Everything in this repository was made for this game. It is built with [Godot](https://godotengine.org) and
.NET. No licence chosen yet: all rights reserved.

The history was tidied before publishing: times and working notes were left out.
