# g3d · Sokoban CLI

The CLI has a separate .NET 10 solution and embeds the GUI's 13 maps. `list`, `solve`, `recipe check` and the default test suite run on the CPU. Graph layout, rendering and the optional GPU test use an OpenGL 4.5 core context in a hidden window. They need a graphics driver and desktop session. Tested on Windows with Intel Arc. The original GUI is independent.

## Run from the repository root

```powershell
dotnet test src/Graphs3D.Cli.slnx -c Release
dotnet run -c Release --project src/Graphs3D.Cli -- list
dotnet run -c Release --project src/Graphs3D.Cli -- solve online45 --out runs/online45
```

For repeated runs, publish once. The framework-dependent executable uses the installed .NET 10 runtime.

```powershell
dotnet publish src/Graphs3D.Cli -c Release -o artifacts/g3d
.\artifacts\g3d\g3d.exe render online45 --out runs/online45.png
.\artifacts\g3d\g3d.exe solve classic1 --mode optimal --out runs/classic1 --max-nodes 100000
.\artifacts\g3d\g3d.exe solve classic2
.\artifacts\g3d\g3d.exe solve src/Graphs3D/maps/sokoban-test1.txt --max-expanded 1000
```

## Animate a take

The [recipe guide](../../examples/README.md) covers rail cameras, growth, palettes, preview strips, scene sharing, selecting frames, resuming and optional FFmpeg encoding. After publishing, try a short follow, an orbit or the Classic 1 flyby.

```powershell
.\artifacts\g3d\g3d.exe recipe check examples/online45-follow.take.json
.\artifacts\g3d\g3d.exe bake examples/online45-follow.take.json
.\artifacts\g3d\g3d.exe take examples/online45-follow.take.json --out runs/follow --ss 2
.\artifacts\g3d\g3d.exe take examples/online45-orbit.take.json --out runs/orbit --ss 2
.\artifacts\g3d\g3d.exe strip examples/classic1-growth.take.json --out runs/growth.png
.\artifacts\g3d\g3d.exe take examples/classic1-flyby.take.json --out runs/flyby --profile 720p
```

## Render a still

`g3d render <level-id|map.txt> --out image.png` solves the map in auto mode, builds a graph around the solution, settles the layout on the GPU and writes a PNG. It requires a verified solution. You can run it directly without a previous `solve` export.

| Scene | Overview | Follow |
|---|---|---|
| `online45` · all 79 positions · pushes 8 and 12 of 14 | ![Online 45 overview](../../img/cli/online45-overview.png) | ![Online 45 follow](../../img/cli/online45-follow.png) |
| `classic1` · 10,000 positions · push 45 of 103 | ![Classic 1 overview](../../img/cli/classic1-overview.png) | ![Classic 1 follow](../../img/cli/classic1-follow.png) |
| `classic1` · 100,000 positions · same push | ![Classic 1 overview at higher density](../../img/cli/classic1-overview-100k.png) | ![Classic 1 follow at higher density](../../img/cli/classic1-follow-100k.png) |

The open ring marks the start and the turquoise diamond marks the goal. The white marker follows the chosen solution. Gold shows completed pushes and orange shows the rest. The renderer draws this route over the other branches. Teal positions can reach a win, coral positions cannot, and blue ones have an unknown outcome in the partial graph. The board shows the actual player square and crates immediately after the selected push. A check mark indicates a parked crate. The first one in `classic1` appears at push 45.

Generate full HD versions of the previews above with the published CLI. The committed examples are 960 × 540.

```powershell
.\artifacts\g3d\g3d.exe render online45 --seed 31 --push 8 --yaw 22 --pitch -18 --out runs/phase2/online45-overview.png
.\artifacts\g3d\g3d.exe render online45 --seed 31 --push 12 --view follow --yaw 22 --pitch -23 --distance 5.2 --out runs/phase2/online45-follow.png
.\artifacts\g3d\g3d.exe render classic1 --push 45 --pitch 12 --yaw -10 --out runs/phase2/classic1-overview.png
.\artifacts\g3d\g3d.exe render classic1 --push 45 --view follow --yaw -25 --pitch 18 --out runs/phase2/classic1-follow.png
.\artifacts\g3d\g3d.exe render classic1 --max-nodes 100000 --push 45 --pitch 15 --out runs/phase2/classic1-overview-100k.png
.\artifacts\g3d\g3d.exe render classic1 --max-nodes 100000 --push 45 --view follow --yaw -30 --pitch 12 --distance 7 --out runs/phase2/classic1-follow-100k.png
```

| Option | Default | Behavior |
|---|---|---|
| `--push N` | 0 | Choose an arrival on the solution. Zero shows the initial board. |
| `--view overview` or `--view follow` | overview | Fit the whole graph with space for the board, or point the camera at the selected node. |
| `--yaw Y --pitch P` | 0, 0 | Degrees around the target. Positive pitch places the camera above it. Y is the world up axis. |
| `--distance D` | 5 | Eye distance in layout units, for follow only. |
| `--no-route`, `--no-board` | Both visible | Hide the route highlight and markers or the board independently. |
| `--width W --height H` | 1920 × 1080 | Final dimensions in pixels. |
| `--ss N` | 2 | Supersample each axis by 1 or 2. At 2, the graph renders at twice the width and height before downsampling. The board is drawn at output size. |
| `--max-nodes N` | 10000 | Set the graph budget, including the complete route. The CLI accepts up to 1,000,000. Actual capacity depends on the map, memory and GPU. |
| `--seed N --iterations N` | 11, 400 | Set the initial spatial scatter and number of layout iterations. |
| `--cache DIR` | `.g3d` beside the PNG | Share the same layout between output directories. |
| `--rebake` | Off | Rebuild and replace the matching scene. |
| `--cull auto\|on\|off` | auto | Use GPU filtering for large close views, always run filtering, or draw the full uploaded buffers. |
| `--stats FILE.json` | Off | Save [per-stage timings, geometry counts and memory estimates](../../examples/PERFORMANCE.md). |

**Graph selection.** The renderer grows branches breadth-first from all solution positions so there is context near late pushes even under a small budget. Each edge represents a legal push. Opposite moves share a single drawn link and spring. The complete `online45` graph has 158 directed moves and 136 visible links. The 3D layout uses connections and repulsion, independent of board coordinates.

**Continuity.** The binary `.scene` cache holds the replay, route IDs, positions, color categories and links. Its key covers the map, node budget, seed, iteration count and cache version. Camera, push, overlays and image size can vary without re-solving or moving the nodes. Keep the scene file with the shoot for exact layout continuity. GPU summation order can vary between fresh bakes. A damaged file can be replaced with `--rebake`.

## Solve and export

`solve` accepts a level ID from `list` or a path to a map. Without `--out` it prints a report and skips graph construction.

| Option | Default | Behavior |
|---|---|---|
| `--mode auto` | Yes | On a recognized single-entrance goal room, try a restricted packing order for at most 10,000 expansions. If it fails, run exact search with the remaining budget. Other levels use exact search immediately. |
| `--mode optimal` | | Only use A* with an admissible lower bound. Optimize the number of crate pushes. Walking steps break no ties. |
| `--max-expanded N` | 500000 | Limit the number of search positions expanded across both passes. Zero is valid. |
| `--out DIR` | Off | Write the three files below, replacing previous files of the same names. Use a separate directory per run. |
| `--max-nodes N` | 10000 | With `--out`, limit graph nodes independently of solver work. Choose at least the number of distinct solution positions. |

Exit codes are 0 for a verified solution, 1 for invalid arguments, input or output errors, 2 for a proven unsolvable position, 3 for reaching the expansion limit, and 130 for cancellation. A budget stop leaves solvability undecided. In a two-pass search, discovery counts are summed across passes.

### Example results

For `online45`, the solver finds a minimum of 14 pushes. This replay takes another 26 walking steps. The complete graph contains 79 positions, 158 directed edges and 20 positions that can reach a solution. The root is node 0.

The default mode solves all bundled levels within the default budget. It returns `optimal` for 12 levels, including `classic1` (103 pushes) and `classic2a` (113). For `classic2`, the room shortcut returns `feasible` (137 pushes). This route is verified but may have a shorter alternative.

## Map format

Use the repository's coordinate-header format. The first line holds the player's zero-based column and row. Coordinates start at the upper left and increase right and down. An example with a single push follows.

```text
1,1
#####
# *.#
#####
```

A space is floor, `#` is wall, `*` is a crate, `.` is a goal and `+` is a crate on a goal. This alphabet differs from XSB. Keep leading spaces. Exterior padding is ignored. Crates and goals must have the same positive count. The player can start on an empty goal. Walls must enclose all game pieces.

## Export format, version 1

Each JSON file contains `version`, `game`, `level`, `board` and `route`. The board contains original terrain rows with trailing padding removed, plus a row-major `cells` array of playable `{x,y}` coordinates. The initial `player`, `boxes` and `goals` use **indices into that array**. The route contains **node IDs**, starting with the root and followed by one arrival per push.

- **report.txt** contains the human-readable search result and graph counts.
- **replay.json** contains the solver `status`, `expanded`, `discovered`, `pushes`, `walks` and `moves`. The letters `lrud` mean walk left, right, up or down. Uppercase `LRUD` means push in that direction. Apply them from the actual starting square. During walks the current graph node stays fixed. Advance the route once on every uppercase action. An already solved level has an empty move string and route `[0]`. For `unsolvable` or `budgetExceeded`, moves and counts of actions are null and the route is empty.
- **graph.json** contains `complete`, `nodes` and `edges`. Each node contains its ID, breadth-first depth, crate cells, canonical player region, solved flag, goal reachability and `hasOmittedMoves`. The region is the lowest cell ID the player can reach without pushing. Use the replay for the exact player square. Each edge stores `from`, `to` and `move` with the original crate cell `box` and uppercase `direction`.

Graph generation runs independently of solver pruning. It explores legal pushes breadth-first, reserves space for the solution, merges identical positions, and retains every directed move between included positions. Solved positions are terminal. Node IDs are local to an export. Keep the two JSON files together.

A node's `goal` is `reachable` if a directed path leads to any solved node. If the known graph has no such path but the node can reach an omitted branch, it is `unknown`. Otherwise it is `unreachable`. These labels describe the graph traversal. Even after a solver budget stop, the independent export can discover a goal.

## Code map

- [Game contract](../Graphs3D.Core/IGame.cs) and [graph builder](../Graphs3D.Core/GameGraph.cs) use typed states and moves without a graphics dependency.
- [Sokoban rules](../Graphs3D.Core/Sokoban/SokobanGame.cs) generate one edge per legal push. [Search](../Graphs3D.Core/Sokoban/SokobanSolver.cs) uses a priority queue, best costs per state and deterministic ties. [Bounds](../Graphs3D.Core/Sokoban/PushBounds.cs) combine reverse push distances, minimum-cost matching and deadlock checks.
- [Replay](../Graphs3D.Core/Sokoban/Replay.cs) reconstructs shortest walks between the chosen pushes, then verifies each action from the original player square.
- [ReplayClock](../Graphs3D.Core/Sokoban/ReplayClock.cs) and [TakePlan](Takes/TakePlan.cs) sample actions and cameras by absolute time. [FrameSequence](Takes/FrameSequence.cs) checks the output manifest and the digest of each saved PNG on resume.
- [Render command](RenderCommand.cs) and [scene cache](SceneCache.cs) connect the solver to the [OpenGL renderer](../Graphs3D.Render.OpenGL). The [layout](../Graphs3D.Render.OpenGL/Shaders/layout.comp) and [visibility filter](../Graphs3D.Render.OpenGL/Shaders/cull.comp) share a GPU prefix scan. [PngQueue](Takes/PngQueue.cs) overlaps encoding with rendering. [SokobanBoard](../Graphs3D.Render.OpenGL/SokobanBoard.cs) paints the replay through a separate board overlay interface.
- [Tests](../Graphs3D.Tests) pin the solution sequences and cross-check minimum pushes against complete, unpruned graphs for all seven two-crate maps.
