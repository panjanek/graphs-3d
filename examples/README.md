# Film a Sokoban graph

Run these commands from the repository root in PowerShell with the .NET 10 SDK. Rendering requires an OpenGL 4.5 desktop driver. The examples for each level share a scene file, so a cut between shots preserves the graph layout.

| Scene | Follow | Orbit |
|---|---|---|
| [Online 45](online45.scene.json) · all 79 positions | [12 s at 30 fps](online45-follow.take.json) · 360 frames | [10 s at 30 fps](online45-orbit.take.json) · 300 frames |
| [Classic 1](classic1.scene.json) · 10,000 positions | [92 s at 60 fps](classic1-follow.take.json) · 5,520 frames | [30 s at 60 fps](classic1-orbit.take.json) · 1,800 frames |

Two more shots use the same Classic 1 scene. The [growth shot](classic1-growth.take.json) reveals branches over 16 seconds. The [flyby](classic1-flyby.take.json) travels past pushes 36–50 over 12 seconds and pauses at the first goal.

The [Classic 2a flyby](classic2a-1m.take.json) uses [one million positions](classic2a-1m.scene.json) and a fixed sample of side links. See [large graphs and GPU profiling](PERFORMANCE.md) for measurements and comparison commands.

See [filming the winning path](SHOTS.md) for eleven more recipes, three saturated palettes, soft tracking, live expansion, translucent meshes and a survey of narrow passages and alternative solutions.

```powershell
dotnet publish src/Graphs3D.Cli -c Release -o artifacts/g3d
$g3d = ".\artifacts\g3d\g3d.exe"
& $g3d recipe check examples/online45-follow.take.json
& $g3d bake examples/online45-follow.take.json
& $g3d take examples/online45-follow.take.json --out runs/follow --profile preview --ss 2
& $g3d take examples/online45-orbit.take.json --out runs/orbit --profile preview --ss 2
```

1. **Check** parses the recipe and scene, solves the level, verifies the replay and checks the graph budget. This works without a GPU and writes no files.
2. **Bake** creates or reuses the settled graph, then writes a JSON table of camera poses and replay samples. The CLI prints both paths. The table contains one entry per frame, independent of resolution.
3. **Take** automatically bakes missing inputs and writes `frame-000000.png`, `frame-000001.png` and so on. It draws into a reusable offscreen framebuffer. Press Ctrl+C to stop.

## Preview and render the 720p flyby

Use `strip` to check the framing before rendering a full take. It writes one PNG with frame indices and times. It samples evenly from the first through the last selected frame. Defaults are nine samples, three columns, 480 pixels per image and two samples per axis. Use `--from` and exclusive `--to` for a narrower interval. The strip uses the same scene and baked camera as `take`.

```powershell
& $g3d recipe check examples/classic1-flyby.take.json
& $g3d strip examples/classic1-flyby.take.json --out runs/flyby-strip.png --count 12 --columns 3
& $g3d strip examples/classic1-growth.take.json --out runs/growth.png
& $g3d take examples/classic1-flyby.take.json --profile 720p --out runs/flyby
ffmpeg -framerate 60 -i runs/flyby/frame-%06d.png -frames:v 720 -vf scale=out_color_matrix=bt709 -c:v libx264 -crf 15 -pix_fmt yuv420p -colorspace bt709 -color_trc bt709 -color_primaries bt709 -movflags +faststart runs/flyby.mp4
```

In the Classic 1 follow recipe, inspect frames 1872–2004 for the longest walk (22 steps), 2358 for the first goal and 5400 for the final goal. In the flyby, the camera reaches the first-goal anchor at frame 420. The flyby uses its own clock and leaves the board off.

## Seek and resume

Try a single frame of Classic 1, then fill a five-second interval around the same point. The first crate reaches a goal at frame 2358 (39.3 s).

```powershell
& $g3d take examples/classic1-follow.take.json --out runs/first-goal --frame 2358 --ss 2
& $g3d take examples/classic1-follow.take.json --out runs/first-goal --from 2190 --to 2490 --ss 2 --resume
```

| Option | Effect |
|---|---|
| `--profile preview` | Default, 960 × 540 with 1 sample per axis |
| `--profile 720p` | 1280 × 720 with 2 samples per axis |
| `--profile final` | 1920 × 1080 with 2 samples per axis |
| `--profile 4k` | 3840 × 2160 with 2 samples per axis, rendered internally at 7680 × 4320 |
| `--width W`, `--ss N` | Override the profile. Width is a multiple of 16, height follows 16:9. Use 1 or 2 for supersampling. |
| `--frame N` | Render only index N. Cannot be combined with a range or step. |
| `--from A --to B --step S` | Select A, A + S, … strictly below B. Defaults to the whole take with step 1. Skipping frames preserves their original indices and times. |
| `--resume` | Check the manifest, verify selected PNGs against `frames.sha256`, and write missing or damaged frames. Use the same profile and overrides as the first run. |
| `--writers N` | Take only. Use 1–8 output buffers for concurrent PNG encoding. By default use up to three within a 128 MiB pool. One buffer serializes drawing and encoding. |
| `--cull auto\|on\|off` | Take, strip and render. Auto filters large close views and reveals on the GPU. Keep this setting when resuming. |
| `--stats FILE.json` | Bake, take, strip and render. Save [timings, counts and buffer sizes](PERFORMANCE.md). Use a separate report per run. |
| `--cache DIR` | Share a cache across recipes or reuse a still layout, e.g. `--cache runs/phase2/.g3d`. The default is `.g3d` beside the take recipe. Available on bake, strip and take. |
| `bake --rebake` | Replace the settled scene and rebuild the take. Keep a copy of the old scene if you need to match it later. |

Use a separate output directory for each take and profile. The manifest identifies the baked table, renderer build, graphics device, dimensions, sample count and profile. A changed recipe, even an edit to whitespace within the JSON, can give a new take identity. Never discard the scene cache mid-shoot. Recomputing a GPU layout with the same seed can produce slightly different positions.

## Write a recipe

Both files use `version: 1`. Unknown fields, duplicate keys and settings for the wrong camera or board are rejected. `scene` accepts a path relative to the take or the scene object itself. A map filename is relative to the file containing the game object.

### Scene

- **Game** uses `type: "sokoban"` and `level` from `g3d list` or a [map file](../src/Graphs3D.Cli/README.md#map-format). Set `puzzle` to a numeric heading to read a [collection](SHOTS.md#level-packs).
- **Solve** defaults to `auto`. For a proven minimum-push route use `{"type":"a-star","objective":"fewest-pushes"}`. Both accept `maxExpanded` (default 500000).
- **Graph** uses `solution-neighborhood`. `maxNodes` includes the whole route. Optional `radius` limits the number of directed pushes from any solution state, with zero retaining only the route states. Omitting it allows unbounded depth within the budget. `maxSideMoves` limits new side positions per expanded position, retaining links to existing positions. `deadEnds` defaults to `expand`. Use `one-step` to stop at a dead square or frozen crate group. Use `terminal` to also trim outgoing moves from all other proven losses after reachability analysis.
- **Layout** uses `force`. Set `seed` (11), `iterations` (400) and `edgeLength` (1, a uniform multiplier on settled coordinates). Optional `routeSpacing` (0–5, default 0) pulls successive solution states apart along X before scaling. The scene key includes the map contents and these scene settings.

### Time, movement and camera

Set `duration` in seconds and `fps` as an integer (default 30). Their product must be an integer. Frame i samples exactly i / fps seconds. The endpoint is excluded so a loop with a full turn has no repeated frame. Leave time after `motion.end` for a solved-board hold.

**Replay motion** divides the interval from `start` to `end` between all walks and pushes in the verified solution. A push takes `pushWeight / walkWeight` times as long as a walk. Walking moves only the player. During a push, the crate, player and marker use the same eased fraction. The marker stays on the straight graph edge and the arrival changes the board and node together.

**Follow** requires replay motion. With `lock: "exact"` (default), the camera looks at the marker and smooths the eye over 0.45 seconds at distance 5. With `lock: "soft"`, the eye and target follow a smoothed path over 1.8 seconds at distance 7. Soft lock accepts `safeFrame` (0.05–0.75, default 0.5), the maximum marker displacement from center in units of half the screen height. Override either mode with `smoothSeconds` (zero disables smoothing) and `distance` in world units. The marker and board always follow the original replay.

**Orbit** aims at the center of the settled bounds and fits the entire take once. `margin` is the fractional padding on each side. The camera stays at a constant radius even when the graph turns edge-on.

`yawDeg`, `pitchDeg`, `fovDeg` (vertical field of view) and follow `distance` each accept a number or a curve. Use strictly increasing keys of `[seconds, value]`. Values hold outside the keys. The available modes are `step`, `linear` (default), `smooth` (ease at each end) and `spline` (monotone cubic). Angles stay unwrapped.

```json
{ "keys": [[0, 22], [10, 382]], "ease": "linear" }
```

**Rail** moves the camera along a centripetal Catmull–Rom spline. Use at least two keys. Each `anchor` names a `solution[N]` arrival or `graph.center`. Solution index zero is the initial state. Add a three-component `offset` in world axes (Y up) to locate the eye. Aim at `lookAt` (defaults to the anchor) plus an optional `lookOffset`. Keep the camera clear of its target. The baked orientation carries the previous frame's right axis along the changing sightline to avoid flips.

```json
{
  "t": 7, "anchor": "solution[45]", "offset": [3.5, 1.6, 2.6],
  "lookAt": "solution[45]", "hold": 0.65, "ease": "inout"
}
```

Set `t` in seconds to pin an arrival. The first and last times default to zero and the take duration. The camera splits unpinned intervals by sampled arc length after reserving any `hold` time. Use `ease` values `linear`, `in` to slow on arrival, `out` to accelerate on departure or `inout` for both. Holds stop the eye and target. The FOV curve runs independently. Pin both ends of a stationary pan.

### Growth and styling

`reveal.type` defaults to `all`. To animate expansion, choose `breadth-first` for shortest directed push depth or `discovery` for the order the scene builder added nodes. Set `fraction` to a nondecreasing scalar curve from 0 to 1. Zero retains the root. The camera fits the settled scene once. A new node scales up over `fadeSeconds` (default 0.3) while links extend from earlier endpoints. Allow this much time after the last key for the final branches to finish growing.

Use `reveal.type: "along-route"` with replay motion to reveal the route just ahead of the marker. `leadPushes` defaults to 3. At zero each route point finishes fading in as its incoming push begins. Branch layers start `layerSeconds` apart (default 0.08). The initial state and its lead are already present at time zero. All these modes use a settled layout, so random access works at any frame.

Choose [live expansion](SHOTS.md#live-expansion) to have new positions emerge from their parents, repel one another and settle over time. Try `"reveal": {"type": "live", "leadPushes": 2, "nodesPerSecond": 150, "settleSeconds": 1.55}` with replay motion. The take caches the simulation so frame selection and resume still work. The winning path stays anchored.

Choose `look.palette` of `harbor` (default), `aurora`, `signal`, `voltage` or `laser`. The last three default to `shading: "flat"` and `glow: 0.08`. The others use `lit` and 1. Optional `look.colors` accepts `#RRGGBB` overrides for `background`, `haze`, `reachable`, `dead`, `unknown`, `completed`, `ahead`, `alternative` and `alternative2`. Adjust `edgeOpacity` and `glow` from 0 to 3 or `nodeScale` from 0.25 to 2. Use `deadEdgeOpacity` to override the multiplier on links touching a loss. `nodeOpacity` and `deadOpacity` scale ordinary and losing node alpha independently (0–1, default 1). Set `look.route` to `trail` (completed and remaining pushes in separate colors), `full` (all in the completed color) or `hidden`.

Add `"alternatives": {"count": 2, "minSpan": 5}` inside `look` to [highlight verified winning branches](SHOTS.md#alternative-winning-paths) alongside a visible route. With this option, `recipe check` also builds the directed graph on the CPU and reports where the paths split and rejoin.

For dense views, use `look.nodeFraction` and `look.linkFraction` from 0 to 1 (default 1). Both modes keep the route, its immediate neighbors and every link touching the solution, even at zero. Links require both endpoints. The sample stays fixed across frames. Switching modes leaves the layout, camera and replay intact.

- `look.sampling: "independent"` (default) selects nodes and links independently by ID. At low fractions many positions may appear as isolated dots.
- `look.sampling: "branches"` spends the same node budget on [connected branches](SHOTS.md#sampling-connected-branches). It preserves the parent links back to the route. Only extra links between retained nodes are sampled by `linkFraction`. Optional `crossLinkOpacity` (0–1, default 1) multiplies the opacity of these extra links. Set either to zero for the simplest view.

The board defaults to `off`. A `replay` board accepts any of the four corners, `widthFraction` of frame width and `marginFraction` of frame height. Height is capped at 32% of the image.

## Optional MP4 preview

FFmpeg is separate from the renderer. For the two example ranges above, use a contiguous sequence and the recipe's frame rate.

```powershell
ffmpeg -framerate 30 -i runs/follow/frame-%06d.png -c:v libx264 -crf 15 -pix_fmt yuv420p -movflags +faststart runs/follow.mp4
ffmpeg -framerate 60 -start_number 2190 -i runs/first-goal/frame-%06d.png -frames:v 300 -c:v libx264 -crf 15 -pix_fmt yuv420p -movflags +faststart runs/first-goal.mp4
```
