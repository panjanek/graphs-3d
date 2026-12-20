# Film a Sokoban graph

Run these commands from the repository root in PowerShell with the .NET 10 SDK. Rendering requires an OpenGL 4.5 desktop driver. Each example pair shares a scene file, so a cut between shots preserves the graph layout.

| Scene | Follow | Orbit |
|---|---|---|
| [Online 45](online45.scene.json) · all 79 positions | [12 s at 30 fps](online45-follow.take.json) · 360 frames | [10 s at 30 fps](online45-orbit.take.json) · 300 frames |
| [Classic 1](classic1.scene.json) · 10,000 positions | [92 s at 60 fps](classic1-follow.take.json) · 5,520 frames | [30 s at 60 fps](classic1-orbit.take.json) · 1,800 frames |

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

## Seek and resume

Try a single frame of Classic 1, then fill a five-second interval around the same point. The first crate reaches a goal at frame 2358 (39.3 s).

```powershell
& $g3d take examples/classic1-follow.take.json --out runs/first-goal --frame 2358 --ss 2
& $g3d take examples/classic1-follow.take.json --out runs/first-goal --from 2190 --to 2490 --ss 2 --resume
```

| Option | Effect |
|---|---|
| `--profile preview` | Default, 960 × 540 with 1 sample per axis |
| `--profile final` | 1920 × 1080 with 2 samples per axis |
| `--width W`, `--ss N` | Override the profile. Width is a multiple of 16, height follows 16:9. Use 1 or 2 for supersampling. |
| `--frame N` | Render only index N. Cannot be combined with a range or step. |
| `--from A --to B --step S` | Select A, A + S, … strictly below B. Defaults to the whole take with step 1. Skipping frames preserves their original indices and times. |
| `--resume` | Check the manifest, verify selected PNGs against `frames.sha256`, and write missing or damaged frames. Use the same profile and overrides as the first run. |
| `--cache DIR` | Share a cache across recipes or reuse a still layout, e.g. `--cache runs/phase2/.g3d`. The default is `.g3d` beside the take recipe. Available on bake and take. |
| `bake --rebake` | Replace the settled scene and rebuild the take. Keep a copy of the old scene if you need to match it later. |

Use a separate output directory for each take and profile. The manifest identifies the baked table, renderer build, graphics device, dimensions, sample count and profile. A changed recipe, even an edit to whitespace within the JSON, can give a new take identity. Never discard the scene cache mid-shoot. Recomputing a GPU layout with the same seed can produce slightly different positions.

## Write a recipe

Both files use `version: 1`. Unknown fields, duplicate keys and settings for the wrong camera or board are rejected. `scene` accepts a path relative to the take or the scene object itself. A map filename is relative to the file containing the game object.

### Scene

- **Game** uses `type: "sokoban"` and `level` from `g3d list` or a [map file](../src/Graphs3D.Cli/README.md#map-format).
- **Solve** defaults to `auto`. For a proven minimum-push route use `{"type":"a-star","objective":"fewest-pushes"}`. Both accept `maxExpanded` (default 500000).
- **Graph** uses `solution-neighborhood`. `maxNodes` includes the whole route. Optional `maxSideMoves` limits new side positions per expanded position, retaining links to existing positions. `deadEnds` defaults to `expand`. Use `one-step` to show a branch entering a dead square or frozen crate group and stop there.
- **Layout** uses `force`. Set `seed` (11), `iterations` (400) and `edgeLength` (1, a uniform multiplier on settled coordinates). The scene key includes the map contents and these scene settings.

### Time, movement and camera

Set `duration` in seconds and `fps` as an integer (default 30). Their product must be an integer. Frame i samples exactly i / fps seconds. The endpoint is excluded so a loop with a full turn has no repeated frame. Leave time after `motion.end` for a solved-board hold.

**Replay motion** divides the interval from `start` to `end` between all walks and pushes in the verified solution. A push takes `pushWeight / walkWeight` times as long as a walk. Walking moves only the player. During a push, the crate, player and marker use the same eased fraction. The marker stays on the straight graph edge and the arrival changes the board and node together.

**Follow** requires replay motion. The camera looks at the exact marker. `smoothSeconds` sets the width of a centered smoothing window for the eye. Use zero to disable smoothing. `distance` controls the eye offset in world units.

**Orbit** aims at the center of the settled bounds and fits the entire take once. `margin` is the fractional padding on each side. The camera stays at a constant radius even when the graph turns edge-on.

`yawDeg`, `pitchDeg`, `fovDeg` (vertical field of view) and follow `distance` each accept a number or a curve. Use strictly increasing keys of `[seconds, value]`. Values hold outside the keys. The available modes are `step`, `linear` (default), `smooth` (ease at each end) and `spline` (monotone cubic). Angles stay unwrapped.

```json
{ "keys": [[0, 22], [10, 382]], "ease": "linear" }
```

The Harbor palette supports `look.route` values `trail` (completed pushes in gold, remaining pushes in orange), `full` (all gold) and `hidden`. The board defaults to `off`. A `replay` board accepts any of the four corners, `widthFraction` of frame width and `marginFraction` of frame height. Height is capped at 32% of the image. Phase 3 shows all selected nodes throughout the shot. Rail cameras and progressive reveals are future work.

## Optional MP4 preview

FFmpeg is separate from the renderer. For the two example ranges above, use a contiguous sequence and the recipe's frame rate.

```powershell
ffmpeg -framerate 30 -i runs/follow/frame-%06d.png -c:v libx264 -crf 15 -pix_fmt yuv420p -movflags +faststart runs/follow.mp4
ffmpeg -framerate 60 -start_number 2190 -i runs/first-goal/frame-%06d.png -frames:v 300 -c:v libx264 -crf 15 -pix_fmt yuv420p -movflags +faststart runs/first-goal.mp4
```
