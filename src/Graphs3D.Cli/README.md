# g3d · Sokoban CLI

Phase 1 solves Sokoban and exports the data needed for a future 3D renderer. The CLI has its own solution and requires the .NET 10 SDK to build. It embeds the GUI's 13 maps. No WPF, OpenGL context or GPU is required.

## Run from the repository root

```powershell
dotnet test src/Graphs3D.Cli.slnx -c Release
dotnet run -c Release --project src/Graphs3D.Cli -- list
dotnet run -c Release --project src/Graphs3D.Cli -- solve online45 --out runs/online45
```

For repeated runs, publish once. The framework-dependent executable uses the installed .NET 10 runtime.

```powershell
dotnet publish src/Graphs3D.Cli -c Release -o artifacts/g3d
.\artifacts\g3d\g3d.exe solve classic1 --mode optimal --out runs/classic1 --max-nodes 100000
.\artifacts\g3d\g3d.exe solve classic2
.\artifacts\g3d\g3d.exe solve src/Graphs3D/maps/sokoban-test1.txt --max-expanded 1000
```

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
- [Tests](../Graphs3D.Tests) pin the solution sequences and cross-check minimum pushes against complete, unpruned graphs for all seven two-crate maps.
