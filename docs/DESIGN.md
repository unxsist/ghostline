# GHOSTLINE: concept and design

## The concept
**Pitch.** You're an augmented agent sent into a vertical arcology to kill a waking AI before
dawn. At 22:03 a sniper kills you, every loop. The AI you came to kill catches your mind in the
implant mesh. From then until 05:00 (~22 real minutes) you have no body and hop between the
arcology's residents and machines to find out who betrayed you and what the AI is becoming. Then
the AI wakes, and the night starts over. Only you and the AI remember. It learns what people are
worth by watching how you use them.

**Classic echoes.**
- Deus Ex: the backbone. Many routes in, conspiracy, dry-wit paranoia, environmental storytelling,
  branching endings, adaptive tracker music.
- Dungeon Keeper: possession, expanded into the core verb.
- Black & White: a learning companion. The AI learns from you and its character decides the ending.
- MoHAA: scheduled set-piece tension.

**Decided rules**
| Area | Decision |
|---|---|
| Hopping | Short hops by line of sight from the current host's eyes. Long jumps through mesh relays you discover, unlock and reroute. The central atrium lets sight lines cross floors. **Time freezes while you aim a hop** (Ghost Trick). |
| Hosts | ~40 deeply authored residents plus guards. Key machines: cameras, drones, doors, a few turrets, elevators, terminals. Social stealth means being the right person in the right place, plus automatic barks. There are no dialogue trees. |
| Consequences | Hosts remember a gap after you leave. They talk, report and grow suspicious, and rumours spread as world items. Strong-willed or shielded hosts resist: a struggle, or you're locked out. |
| Violence | Only armed hosts (guards, gangers) can fight. It's loud, raises the alert, and the AI notices. Civilians can never be made into weapons. |
| Fail state | Mesh purge: weirdness and trace raise a world alert ladder, hunter daemons chase your signal, and getting purged resets the night early. |
| Time | You can wait in the mesh to skip forward. A possessed camera can scrub its recorded footage from earlier in the loop (a deterministic replay). There is no self-rewind. |
| Carry-over | Knowledge on an automatic case board (Outer Wilds ship log) plus the AI's learned character. You never get mechanically stronger. |
| AI companion | A voice in the mesh only, as text plus glitch audio. It starts out speaking in borrowed fragments (residents' mail, ads, your last words) and finds its own voice. It learns on two axes, **care ↔ use** and **violence ↔ ingenuity**. |
| Agent | A fixed, named character (JC Denton-style) with a handler and a history. Loop 1 opens with a short infiltration in your own body (22:00–22:03). Later loops start in the mesh at 22:03. Your body can never be saved. |
| Endings | Deus Ex-style branches (about 4–6), decided by the AI's trait bands, key facts, and a final choice at dawn. |
| Story channels | Environment (terminals, mail, posters, tickers), hosts' private lives read while possessed, the AI's voice. |
| Readability | Vision cones, sound rings and suspicion are **always visible**. |
| Set pieces | The blackout (01:30 in the full game) and the penthouse gala (a Hitman-style social playground). A raid and a riot can come later. |
| World | One vertical arcology. Floors go from warm, cluttered slum below to cold, white corporate above. Deus Ex 1 palette (blue-grey, green CRTs, fluorescent tubes) on brutalist concrete bones. Single-player, fully authored. |
| Look | Top-down 3/4 view, "HD pixel + modern light", base resolution 640×360. Blender renders to pixel sprites with normal maps; residents are paper dolls. |
| Audio | Adaptive tracker-style music (a homage to Deus Ex's UMX module switching). Synthesised SFX. |
| Platforms | Linux, Windows and macOS with mouse and keyboard, plus full gamepad and Steam Deck support. |
| Vertical slice | The **corporate floor + penthouse gala**, with the blackout able to hit it. |

## Research summary
- **Market gap:** no pixel-art top-down immersive sim in the Deus Ex mould exists.
  - Weird West (3D, 78%) is the only top-down immersive sim.
  - Pixel stealth sells: Intravenous 2 at 95%, Gunpoint at 97%.
  - Deus Ex Remastered was delayed indefinitely in Dec 2025.
  - Shadows of Doubt (~1M sold) proves the appetite for a simulated city. Its reviews fell over
    repetitive generated cases, which supports authored content on a simulated stage.
  - Closest relatives: Ctrl Alt Ego (a possession immersive sim), The Sexy Brutale (schedules in
    a loop), Ghost Trick (hop puzzles), Outer Wilds (a knowledge-only loop).
- **Mechanics:** possession, loops and learning creatures all existed by 2001–03. What's new is
  depth and combination: possession inside a fully scheduled, deterministic world that you replay
  with knowledge.
- **Tech:** Godot 4.7.2 stable (4.8 is in feature freeze and needs .NET 10).
  - Keep agents as data on a fixed tick, not as nodes; no RVO avoidance.
  - Pixel-perfect settings: 640×360, viewport stretch, integer scale, aspect expand (the Deck
    gets a 640×400 view), nearest filtering, 2D snapping.

## Architecture
### Sim (deterministic, the heart of the loop)
- **Clock:** 30 ticks/s. The night runs 22:00→05:00, with `TicksPerGameMinute` set in content
  (43 for the slice, a 10-minute night; 96 for the full game, about 22 minutes).
- **Determinism:** integer/Q10 fixed-point math and a committed trig table.
  - The RNG is counter-based per entity (SplitMix over seed, entity, purpose and tick). The
    baseline night repeats exactly and a change stays local to what it touches.
  - Floats, `System.Random`, time APIs and unordered iteration are banned, through
    BannedApiAnalyzers plus a lint test.
  - A fixed system order runs each tick (commands → director → power → schedules → perception →
    rumours → decisions → paths → locomotion → interactions → machines → combat → possession →
    mesh/alert → knowledge/ethics → events). An xxHash64 hash-trail entry is written every 300 ticks.
- **World:** floors are grids of 0.5 m cells, and portals (doors, stairs, elevator, vents) join them.
  - Pathing is our own A* plus a portal graph, time-sliced at 2,000 node expansions per tick.
    No RVO; agents reserve cells.
  - Line of sight is an integer supercover check. Across floors, the sight line may only pass
    through atrium `Void` cells.
  - Lights are sim entities on circuits, which is how the blackout works.
- **Residents:**
  - Authored schedule blocks drive reusable routines and activity state machines.
  - A reactive utility layer handles concerns that come *only* through perception: Investigate,
    Report (creates a Report item), Gossip (a Rumour entity), SeekHelp, Flee, Confront, Comply,
    Fight.
  - Social stealth compares the zone's `allowed_roles` with the host's role and checks behaviour
    anomalies. Deflect barks lower concern.
- **Possession:**
  - A hop needs range, line of sight from the host's eyes, and no shielding.
  - Resistance compares the target's Will + Shield against your Grip + Leverage, where Leverage
    comes from known secrets. The result is Clean, Struggle or LockedOut.
  - Machine verbs: camera (pan, hop to anyone in its view, **footage scrub**), door, drone,
    turret, elevator, terminal.
  - Leaving a host writes a `GapEpisode` into that host's memory only.
  - **Aiming a hop pauses the sim** (no ticks while aiming). Loop 1's agent body is a controllable
    non-mesh host until the 22:03 event.
- **Camera footage scrub:** a possessed camera replays what its view saw earlier this loop. The
  sim reconstructs that window from the snapshot ring plus the recording, and the case board
  logs the facts it shows.
- **Time skip:** "wait in the mesh until HH:MM" runs the sim headless at full speed, cancelled
  by any alert event. A whole night runs in ≤ 3–5 s headless, so this is cheap.
- **Mesh and purge:**
  - Discovered relays and links make up a graph you travel; firewalls need credential facts, and
    patch panels or routers reroute links.
  - Trace accumulates as you move through monitored parts of the mesh.
  - The world alert ladder runs Calm → Uneasy → Investigation → Lockdown → Purge. It is fed by
    Report items, camera anomalies and trace.
  - At Purge, hunter daemons chase you along the mesh graph. Ways out: hop off-mesh, cut a
    link, go quiet.
- **Knowledge:**
  - Facts come with sources (terminal, conversation, a host's thought or inbox, an item,
    witnessing) and unlocks (codes, relays, links, leverage).
  - A sightings ledger builds each resident's timeline.
  - The automatic case board is meta state that persists across loops.
- **Companion:**
  - About 10 ethics tags are emitted by the sim systems: Harm, Kill, Mercy, Protect, CleanExit,
    Coerce, Theft, MachineOnly, Expose, Discretion. They are tallied per loop and over the
    whole game.
  - The tallies feed **two axes, Care↔Use and Violence↔Ingenuity**, sorted into low/mid/high
    bands with hysteresis.
  - Lines are picked deterministically by trigger, condition and band. `ghl sim
    companion-report` makes the model inspectable.
- **Set pieces:** JSON5 phases gated by a compiled condition language, and hooked to world state
  so the player can cause, prevent or exploit them. For example, the blackout depends on a
  breaker overload a resident triggers.
- **Loops and saves:**
  - `LoopRunner` starts every loop from the pure-content baseline.
  - The game autosaves meta at the end of each loop.
  - A suspend-save (snapshot, recording, meta) is deleted on load (the Outer Wilds model).
  - Recordings (`tick:kind:a,b,c`) drive bot tests, replays and the footage scrub.

### Godot presentation
- **SimHost:** a fixed-step accumulator (at most 8 steps per frame). The view interpolates
  positions and rounds them to the 640×360 grid. Animations are driven by the sim tick, so
  captures are reproducible.
- **Input:** `ControlMapper` turns the InputMap into `Command`s.
  - Gamepad and mouse are equal from the start.
  - In hop-aim mode (time frozen) the stick or mouse cycles candidates sorted by angle and
    distance.
- **View:**
  - Floors are `TileMapLayer`s. Walls are y-sorted with a per-tile origin and get
    `LightOccluder2D`s.
  - Agents are two `Sprite2D`s (body + head) with `sprite_palette.gdshader`, an index map
    recoloured through a palette LUT row per resident.
  - Lights: a `PointLight2D` pool mirroring sim lights (≤ 32 visible, ≤ 8 casting shadows) under
    a night `CanvasModulate`.
  - A wall-cutaway shader around the host.
  - The atrium is a `clip_children` window into the floor below, offset 64 px and darkened, with
    its own light-mask bit.
- **Multiple floors:** one floor is shown at a time, with the atrium window looking down, edge
  markers for hop candidates on floors above, and a 64 px camera tween per floor change.
- **FX:** hop beam, ghost vision (candidate outlines coded by shape and colour), possessed rim,
  CCTV overlay, purge static, gap shimmer. **Cones, sound rings and suspicion are drawn at all
  times.**
- **UI:** HUD (clock, host panel, trace and alert), speech bubbles, AI voice panel (glitch text),
  the host's private-life panel (inbox, notes, thoughts), case board (cards, strings, timelines).
- **Tools:**
  - `--selftest` (engine-assumption checks), shot-plan capture, F3 debug overlay, dev scrubber,
    perf JSON plus hitch report.
  - `--watch` hot-reloads `content/` in-process and fast-forwards to the current tick.

### Art pipeline (Blender → pixel)
- **Projection:** orthographic at 48.6° elevation and 24 px/m, so a 0.5 m cell is 12×9 px and a
  person is about 28 px tall.
- **Rendering:** supersampled 4× in Cycles on the CPU, rendering the slot index, normal, AO and
  depth passes.
- **`pixelize.py`:**
  - majority-vote downscale, tone quantised into palette ramps;
  - a selective 1 px outline plus inner depth lines, and single-pixel cleanup;
  - mirroring: 5 directions rendered, 3 mirrored.
- **Paper doll:**
  - one shared rig;
  - 4 body types; outfits are offset shells so one outfit fits every body;
  - a separate head and hair sheet anchored per frame;
  - looks are exported from content (`ghl content export-looks`).
- **Animations, 8 directions:** idle, walk, run, sneak, use, sit, sleep, talk, aim, shoot, hit,
  down, dead, restrained, struggle, possessed-enter and gap-wake.
- **Palette:** 12–16 OKLCH ramps of 5 tones (`ramps.toml`) → `palette.json` + `palette_lut.png`.
- **Environment:**
  - Floor tiles come from numpy patterns; wall modules are autotiled by a bitmask.
  - Props and machines are Blender kits; neon and screens are emissive sprites.
  - The corporate and penthouse kit comes first (the slice), slum kits later.
- **Font:** glyphs authored as text, built into a PNG atlas plus a BMFont `.fnt`.

### Audio
- **`Ghostline.Audio`:** a plain C# tracker engine (PolyBLEP oscillators, FM, noise, ADSR, SVF
  filters, tracker effects), deterministic.
  - Modules are tracker text in `content/music/*.ghm.json5`, with sections (ambient, tension,
    chase, blackout, gala, dawn, death) and stems.
  - `ghl audio render` writes WAV and then OGG (ffmpeg) with bar and beat metadata.
- **`MusicDirector`:** an `AudioStreamInteractive` of sections, each an `AudioStreamSynchronized`
  of stems, switching on bars by alert level, hunters, set piece and zone. This rebuilds Deus
  Ex's UMX switching. A live generator mode is decided later.
- **SFX:** an sfxr port with recipes in JSON5, baked to WAV. The AI's voice is made of glitch
  grains.

## Decision log
- **2026-10-05, the look changes:** the code-drawn 2D sprites read as generic programmer art.
  GHOSTLINE now renders real 3D at a low resolution as pixel art with modern lighting (the
  t3ssel8r route): props, people and the arcology are built in code as low-poly meshes, lit with
  soft shadows, volumetric haze, bloom, SSR/SSAO/SSIL, and pixelised by a post pass. The isometric
  camera (yaw 35, pitch 55) replaces the flat 3/4 view. The Blender-to-sprite pipeline in this plan
  is superseded; Blender may still author hero meshes later.
- **2026-10-05, sharp, fast and loud:** the first Mac build played blurry, slow
  and unclear. The slice is reworked:
  razor-sharp 3D pixel art, Hotline Miami snappiness, more action, no waiting.
  - Look: a straight-on 3/4 camera (yaw 0, pitch 55) so walls are clean pixel lines; finer pixels
    (~360 rows); diorama walls (walls in front of rooms cut low); light in hard bands with crisp
    bloom and hard shadows; no volumetric haze, glow smear or soft AO.
  - Feel: hosts move at 3.4 m/s in any direction with instant start and stop, aim at the mouse,
    slide through doorways; the view interpolates between ticks; the camera leans toward the aim.
  - Action: click attacks. Armed hosts shoot (one hit kills); anyone else punches (a knockout).
    Guns drop and can be picked up. Gala security contractors (armed, possessable) patrol the floor
    and fire after a visible 0.4 s telegraph. This drops "civilians are never weapons".
  - Death: if your host dies you get a breath of slow time to hop out; miss it and the night
    restarts at once (knowledge kept). Aiming a hop slows time to a crawl instead of freezing it.
  - Pacing: the loop-1 opening is ~14 s; cards close on one key; the footage is skippable; one goal
    is always on screen with a marker.
- **2026-10-05, the painted isometric look:** the sharp 3D-pixel look was still hard to read (people
  blending in, walls/floors/objects mushing, too dark, too much noise). After a
  three-way bake-off: true 2:1 isometric, dollhouse rooms, flat paint with light painted on (no
  dynamic light), dark outlines on everything, each area its own colour (clean walls, coloured
  floors), each role its own uniform colour, people ~70 px with more detail and fluid animation.
  The HUD stays. References: Syndicate / Crusader for the world, Hotline Miami for readability.
