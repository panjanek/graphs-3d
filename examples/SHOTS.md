# Filming the winning path

Start with [Boxoban 634](boxoban634-follow.take.json) for the clearest decisions or [Classic 1 growth](classic1-sprout.take.json) for an overview using only bundled data. All takes below use 60 fps. Frame ranges have exclusive ends. The take recipes contain the whole replay where one is used, so you can render a different interval without changing the speed.

| Shot | Scene positions | Suggested frames | What to look for |
|---|---:|---|---|
| [Boxoban 352 live follow](boxoban352-live.take.json) | 935 | 0–900 | Follow all 31 pushes while new branches spread from the route |
| [Boxoban 352 live wide](boxoban352-live-wide.take.json) | 935 | 0–900 | The same expansion in a fixed wide shot |
| [Boxoban 331 flyby](boxoban331-alternatives.take.json) | 1,176 | 0–720 | Two 22-push branches with a shared opening and finish |
| [Boxoban 348 forks](boxoban348-alternatives.take.json) | 1,100 | 282–382 | At push 18 the amber branch rejoins and the cyan branch begins |
| [Boxoban 530 orbit](boxoban530-orbit.take.json) | 73 | 0–720 | A loop around twelve consecutive forced decisions |
| [Boxoban 634 follow](boxoban634-follow.take.json) | 629 | 0–960 | Enter a junction, then thread a narrow passage |
| [Classic 1 growth](classic1-sprout.take.json) | 2,288 | 0–960 | Pull back while the solution and its two outer layers grow |
| [Collection Level 1](sokoban1-corridor.take.json) | 6,047 | 3600–4800 | The dense opening gives way to a narrow finish. Watch frames 4086–4380 |
| [Classic 1 filtered follow](classic1-filtered.take.json) | 98,917 | 720–1620 | Follow a bright route through a translucent cloud. 44,879 nodes uploaded |
| [Classic 2a sweep](classic2a-sweep.take.json) | 998,794 | 0–720 | Fly past the large clusters. 310,581 nodes and 203,129 links uploaded |
| [Classic 2a branches](classic2a-branches.take.json) | 998,794 | 0–720 | Dive between connected branches. 19,342 nodes and 28,506 links uploaded |

Run from the repository root after [publishing the CLI](README.md). Recipes named `classic*` use embedded maps. The other recipes need the corresponding text file below.

```powershell
$g3d = ".\artifacts\g3d\g3d.exe"
& $g3d strip examples/classic1-sprout.take.json --out runs/sprout.png
& $g3d take examples/classic1-filtered.take.json --profile 720p --from 720 --to 1620 --out runs/filtered --stats runs/filtered.json
ffmpeg -framerate 60 -start_number 720 -i runs/filtered/frame-%06d.png -frames:v 900 -vf scale=out_color_matrix=bt709 -c:v libx264 -crf 15 -pix_fmt yuv420p -colorspace bt709 -color_trc bt709 -color_primaries bt709 -movflags +faststart runs/filtered.mp4
```

## Choosing a look

Set `look.route` to `full` for one unbroken bright path. To compare the three palettes on the same board and camera, change only `look.palette` and render frame 384 of Boxoban 634. Use separate output folders. The cached positions stay identical.

| Palette | Solution | Proven loss and incident links | Other positions |
|---|---|---|---|
| `signal` | Green `#21FF48` | Red `#FF1822` | Deep blue `#1347C8` |
| `voltage` | Yellow `#FFE000` | Crimson `#FF203D` | Cobalt `#244DFF` |
| `laser` | Cyan `#00F5FF` | Pink `#FF0054` | Violet `#5032C9` |

Signal is a good starting point. Voltage separates the solution from the losses by brightness as well as hue. All three group unknown and solvable side positions together. For a diagnostic view, override `look.colors.unknown` with a separate color. Unknown means some successor was omitted and the available graph gives no proof either way.

For a large flyby, start at `nodeOpacity: 0.12`, `deadOpacity: 0.59`, `edgeOpacity: 0.43` and `deadEdgeOpacity: 0.75`. Context uses alpha blending in stable draw order, so overlapping translucent nodes approximate depth. The path has its own depth pass.

## Live expansion

The [follow shot](boxoban352-live.take.json) starts with just the root. The camera follows the white marker between clusters and pulls back as the last positions settle. The [wide shot](boxoban352-live-wide.take.json) uses the same scene, replay clock and simulation settings, so you can cut between them at the same frame index. Both use [Boxoban Hard](#level-packs) puzzle 352. Keep the same cached scene for both.

```powershell
& $g3d take examples/boxoban352-live.take.json --profile 720p --out runs/live/flyby --stats runs/live/flyby-stats.json
& $g3d strip examples/boxoban352-live-wide.take.json --from 150 --to 871 --count 4 --columns 2 --width 736 --out runs/live/expansion.png
ffmpeg -framerate 60 -i runs/live/flyby/frame-%06d.png -frames:v 900 -vf scale=out_color_matrix=bt709 -c:v libx264 -crf 14 -pix_fmt yuv420p -colorspace bt709 -color_trc bt709 -color_primaries bt709 -movflags +faststart runs/live/boxoban352-live.mp4
```

Add a `reveal` object to any take with replay motion. All settings after `type` are optional.

```json
{
  "type": "live",
  "leadPushes": 2,
  "layerSeconds": 0.2,
  "nodesPerSecond": 150,
  "fadeSeconds": 0.23,
  "settleSeconds": 1.55
}
```

| Setting | Default | Effect |
|---|---:|---|
| `leadPushes` | 2 | How many solution pushes to reveal ahead. The first few appear during the lead-in. At 0, each destination is ready just as the marker starts moving toward it. |
| `layerSeconds` | 0.16 | Minimum delay before a side node can spawn from its parent, in seconds (0.01–60). |
| `nodesPerSecond` | Unlimited | Optional cap on new side nodes per second across the whole scene (1–1,000,000). The solution has a reserved schedule. |
| `fadeSeconds` | 0.3 | Time to grow a sphere to its full size and fade in the attached links. |
| `settleSeconds` | 1.1 | Duration of local movement after discovery, in seconds (0.05–10). |

The solver and scene builder first select the graph using the usual limits. During take baking, a queue releases children in order of readiness along the same discovery tree used for branch sampling. Each new side node starts near its parent's current position. Springs act on discovered links and a spatial grid finds nearby nodes for repulsion. The new nodes move under damping, then settle at their cached coordinates. Older nodes stay fixed and influence the new ones. The solution stays fixed throughout so the camera, board and marker share the original replay.

Use a higher rate or smaller radius if the branches lag behind the player. The rate applies before visual sampling. `bake` prints how many positions are scheduled by the last frame. Allow extra time for the last ones to settle. On this shot the last node appears at 11.92 s, the solution finishes at 12.95 s and motion settles by 13.48 s.

The take table stores discovery times and nine XYZ checkpoints per node (108 bytes before base64 encoding). A GPU compute pass interpolates them at absolute frame time before culling. Sampling compacts the uploaded tracks, and alternative strokes use the same motion as their nodes. The `live` entry in per-frame GPU timings measures this pass. Use `along-route` for the lighter fixed layout with growing links.

## Alternative winning paths

On [Boxoban 331](boxoban331-alternatives.take.json), follow the white marker along the green route. After six pushes (2.60 s) the amber path splits off. Both paths spend 22 pushes apart and reach the same crate arrangement and player region at push 28 (8.07 s). The last 13 pushes are shared. Both solutions are optimal at 41 pushes. [Boxoban 348](boxoban348-alternatives.take.json) has two consecutive forks along a 24-push solution. Try frame 382.

```json
"look": {
  "palette": "signal",
  "route": "full",
  "alternatives": {"count": 2, "minSpan": 5, "fromPush": 0, "toPush": 24},
  "colors": {"alternative": "#FFBF00", "alternative2": "#0AF5FF"}
}
```

Omit `alternatives` to keep the original view. An empty object requests one path. All four fields are optional.

| Field | Default | Meaning |
|---|---|---|
| `count` | 1 | At most one or two forks. Their interiors share no nodes with the primary path or each other. |
| `minSpan` | 3 | Minimum number of primary pushes between split and rejoin, at least 2. |
| `fromPush` | 0 | Earliest allowed split. Zero is the initial position. |
| `toPush` | Last push | Latest allowed rejoin, inclusive. |

Rings mark the junctions. The marker, board, trail and camera anchors still follow the primary solution. The extra strokes keep their colors throughout the shot and respect animated reveals. Each has a separate buffer for its positions and reveal times, so even zero sampling fractions preserve the strokes. Adding them leaves the context sample and settled layout unchanged. The graphics stats report their push counts in `alternativeSegments`.

The search uses directed pushes in the selected graph. It works backwards from possible rejoins, accounting for the cost of the remaining solution. It favors wide forks, breaking ties by how many crate squares differ along the way. Each replacement uses at most as many pushes as the original segment. If the solver proved a minimum, every highlighted solution has that same push count. Otherwise the replay establishes a win without proving optimality.

`recipe check` and `bake` report the split and rejoin indices. The CLI reconstructs and checks each complete solution including walks after the rejoin, since the player may arrive on a different square. The cached take table stores each full `moves` string and only the fork's node IDs, including both endpoints. A new take can rebuild the directed graph from the cached replay. A cached take skips that search.

If fewer paths are found than requested, the CLI reports the shortfall and renders the available paths. Try a wider interval, smaller `minSpan`, or higher scene graph limits such as `radius`, `maxSideMoves` and `maxNodes`. Changing the display sample cannot recover omitted pushes.

For a bundled example, add `"alternatives": {"count": 2, "minSpan": 5}` inside `look` in a copy of [Classic 2a branches](classic2a-branches.take.json). Frame 60 shows the 107-push and 103-push branches against the same 19,342 sampled positions as the original take.

## Sampling connected branches

The [branches take](classic2a-branches.take.json) reuses the [sweep](classic2a-sweep.take.json) layout. Try frame 30 for a wide view and 290 for a close pass. Its `look` uses `"sampling": "branches"`, `"nodeFraction": 0.018` and `"crossLinkOpacity": 0.24`.

The sampler reconstructs a parent for each side position from the first link that discovered it. Each solution position gets as many optional nodes as independent sampling would have selected among its descendants. It fills that quota depth first, finishing a branch before starting a sibling. The final branch at a given position can be partial. Increasing the fraction retains the previous nodes. Discovery order favors earlier moves, so use the full graph to study move frequencies.

The winning path, all links touching it and the sampled parent chains survive even at `linkFraction: 0`. Use `linkFraction` to thin extra links or `crossLinkOpacity` to fade them without thinning. The latter multiplies the applicable edge opacity. The sample is computed once before GPU upload and preserves the original node positions and reveal times. A camera can still crop a branch, and growth may hide links temporarily.

For matched comparisons, use the same take and cache for both renders. Omit `crossLinkOpacity` in both and change just `sampling`. Here are counts measured with `--stats` and all links between surviving nodes. Both pairs use the same 998,794-position graph.

| Take | Fraction | Sampling | Uploaded nodes | Uploaded links | Isolated | Disconnected from route |
|---|---:|---|---:|---:|---:|---:|
| Branches | 0.018 | independent | 19,342 | 3,023 | 16,613 | 17,799 |
| Branches | 0.018 | branches | 19,342 | 28,506 | 0 | 0 |
| Sweep | 0.31 | independent | 310,581 | 203,129 | 134,868 | 160,579 |
| Sweep | 0.31 | branches | 310,581 | 576,661 | 0 | 0 |

Retaining connected structures can substantially increase link count and drawing cost. Lower the node fraction first for more space between clusters.

```powershell
& $g3d take examples/classic2a-branches.take.json --profile 720p --out runs/branches-take --stats runs/branches-take.json
ffmpeg -framerate 60 -i runs/branches-take/frame-%06d.png -frames:v 720 -vf scale=out_color_matrix=bt709 -c:v libx264 -crf 14 -pix_fmt yuv420p -colorspace bt709 -color_trc bt709 -color_primaries bt709 -movflags +faststart runs/branches.mp4
```

## Shaping the graph

- **Branch thickness** starts with `graph.radius`. A radius of 2 includes all states within two forward pushes of any solution position, subject to budgets and pruning. Try 3–4 to see substantial side branches. The graph expands all solution positions as a single first frontier. A tight budget can leave the last layer uneven. `maxSideMoves` limits newly discovered children per position.
- **Dead ends** use `deadEnds: "terminal"` to stop at proven losses. The builder detects local Sokoban deadlocks early, propagates reachability backward and clips outgoing moves from losing components. A terminal position can still have multiple incoming edges. Discovery and proof can consume part of `maxNodes` before clipping. Limiting the graph can make a previously proven loss unknown.
- **Spacing** uses `layout.routeSpacing`. Each branch follows the first solution state from which it was discovered. The layout pulls successive solution states toward evenly spaced X coordinates and pulls side positions more lightly. Both transverse axes stay free. A value of 0 keeps the old force layout. Try 0.6–0.9 for Classic 1 or 1.25 for the million-position sweep. Too high a value stretches cross-links.
- **Tracking** uses `camera.lock: "soft"`. Try distance 7, a 2-second smoothing window and `safeFrame: 0.48`. On the 960-frame Boxoban 634 take the marker stayed within 88 pixels of center at 720p. RMS eye acceleration fell from 12.51 to 2.79 world units per second squared compared with exact lock and 0.45-second smoothing at the same distance. The measurement used second differences of the baked eye positions. The framing bound applies to the marker center on a follow camera. A rail has its own independent path.
- **Growth** uses `reveal.type: "along-route"`. The growth take leads the marker by four pushes, adds one branch layer every 0.12 seconds and grows each node over 0.42 seconds. It computes a birth time per node and grows links from the earlier endpoint. The entire graph has already settled, so seeking to any frame reproduces the same picture. The [GUI](../src/Graphs3D/Models/AppContext.cs) can also add actual states during simulation.

For thicker branches, try this variation on bundled Classic 1. At the same six-push radius, limiting new side moves to 2, 3 or 4 yielded 2,459, 10,183 and 23,880 positions. Three gave the clearest gaps between clusters. A small side limit biases the sample toward earlier legal moves. Remove that limit when comparing the actual choices open to the player.

```json
{
  "version": 1,
  "scene": {
    "version": 1,
    "game": {"type": "sokoban", "level": "classic1"},
    "graph": {"type": "solution-neighborhood", "maxNodes": 100000, "radius": 6, "deadEnds": "terminal", "maxSideMoves": 3},
    "layout": {"type": "force", "seed": 11, "iterations": 400, "routeSpacing": 0.88}
  },
  "duration": 12,
  "fps": 60,
  "camera": {"type": "orbit", "yawDeg": {"keys": [[0,10],[12,80]]}, "pitchDeg": 14, "margin": 0.04},
  "look": {"palette": "signal", "nodeScale": 1.55, "edgeOpacity": 1.5, "nodeOpacity": 0.42, "deadOpacity": 0.95}
}
```

In the Classic 2a sweep, 55% of positions in the outer distance quartile were red, compared with 42% in the innermost quartile. For Boxoban 634 those numbers were 67% and 73%. This measures straight-line distance from each off-route position to its nearest route point before sampling. The force layout has no rule placing losses on the surface. The percentages and camera measurements can vary slightly after a fresh GPU bake.

## Level packs

These local text files are ignored by Git. Download any missing pack from [Still Yet Another Sokoban](https://github.com/davidjoffe/sokoban/blob/main/data/sokoban/levels/default.txt) or Arthur Guez et al., [An investigation of Model-free planning: boxoban levels](https://github.com/google-deepmind/boxoban-levels) (2018). For Boxoban we use the first hard collection, `hard/000.txt`.

```powershell
if (!(Test-Path examples/levels/default.txt)) {
    Invoke-WebRequest https://raw.githubusercontent.com/davidjoffe/sokoban/main/data/sokoban/levels/default.txt -OutFile examples/levels/default.txt
}
if (!(Test-Path examples/levels/hard.txt)) {
    Invoke-WebRequest https://raw.githubusercontent.com/google-deepmind/boxoban-levels/master/hard/000.txt -OutFile examples/levels/hard.txt
}
```

Use `{"type":"sokoban","level":"levels/hard.txt","puzzle":634}` in a scene under `examples`. Puzzle numbers are the printed numeric headings. The reader accepts plain headings or a leading semicolon, blank or `~` separators and standard ASCII Sokoban tiles including `+` for a player on a goal and `*` for a crate on a goal. Omitting `puzzle` keeps the original [map format](../src/Graphs3D.Cli/README.md#map-format).

### Finding corridors and forks

The [CPU survey](levels/Survey.cs) takes a pack, first and last labels (inclusive) and a per-level solver expansion budget. Run with the .NET 10 SDK. It emits CSV. An exhausted budget leaves the graph columns empty.

```powershell
dotnet run -c Release --file examples/levels/Survey.cs -- examples/levels/hard.txt 0 999 25000
dotnet run -c Release --file examples/levels/Survey.cs -- examples/levels/hard.txt 0 999 25000 --alternatives
dotnet run -c Release --file examples/levels/Survey.cs -- examples/levels/default.txt 1 1 500000
```

Use `--alternatives` to append `Split`, `Rejoin`, `Span` and the same three columns for a second candidate. Each candidate spans at least three pushes. To find a long fork with a shared opening and finish, filter for `Split > 0` and `Rejoin < Pushes`, then sort by descending `Span`. Check the chosen level with your actual recipe to verify the replay under its graph limits.

The survey grows up to 100,000 positions from the chosen solution with terminal pruning and no radius limit. A forced decision with a trap has exactly one possible escape and at least one provably losing alternative. A narrow run allows one or two escapes and requires a trap at every decision. Unknown successors count as possible escapes. Incomplete decisions break the run. `NarrowStart` counts prior pushes, starting at zero. These are push decisions. Free walking within a connected region is folded into one position.

| Pack and label | Pushes | Forced with a trap | Longest narrow run | Start after push |
|---|---:|---:|---:|---:|
| Boxoban 530 | 17 | 12 | 13 | 1 |
| Boxoban 634 | 29 | 16 | 9 | 13 |
| Boxoban 417 | 29 | 12 | 13 | 16 |
| Boxoban 928 | 19 | 6 | 19 | 0 |
| Sokoban collection 1 | 97 | 3 | 8 | 79 |
| Bundled Classic 1 | 103 | 6 | 6 | 81 |

The solver found minimum-push routes for all 1,000 Boxoban puzzles in this pack. The survey also tried all 90 levels in the classic collection at 8,000 expansions and retried the unsolved levels with up to ten crates at 500,000. It verified Level 2 in 137 pushes and found minimum-push solutions for Levels 1, 38 and 78 in 97, 81 and 136 pushes. The remaining searches were inconclusive. The two versions of Level 1 are different maps.
