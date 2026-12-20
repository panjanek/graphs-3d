# Large Sokoban graphs and GPU profiling

The [Classic 2a scene](classic2a-1m.scene.json) selects one million actual positions around a verified 113-push solution. Its 3,938,070 directed pushes yield 3,102,127 distinct springs. The [12-second flyby](classic2a-1m.take.json) keeps all positions, all moves touching the route and a fixed 28% sample of other links. It uploads 870,019 links. Change `look.linkFraction` to 1 to draw the full graph. The scene and its camera anchors stay fixed.

## Try it

Run from the repository root in PowerShell. A first bake uses the CPU solver and graph builder, then the GPU layout. Use an empty cache directory to measure a fresh bake while preserving existing projects.

```powershell
dotnet publish src/Graphs3D.Cli -c Release -o artifacts/g3d
$g3d = ".\artifacts\g3d\g3d.exe"
$shot = "examples/classic2a-1m.take.json"
& $g3d bake $shot --stats runs/million/bake.json
& $g3d strip $shot --out runs/million/strip.png
& $g3d take $shot --profile 720p --out runs/million/frames --stats runs/million/take.json
```

For a controlled comparison, keep the same cached scene, camera, sample count and frame indices. These commands sample 20 frames with a single PNG buffer to isolate the effect of GPU culling.

```powershell
foreach ($mode in "auto", "off") {
    & $g3d take $shot --profile 720p --step 36 --writers 1 --cull $mode --out "runs/million/$mode" --stats "runs/million/$mode.json"
    $report = Get-Content "runs/million/$mode.json" -Raw | ConvertFrom-Json
    $report.graphics.frames | Measure-Object -Property gpuTotalMs,nodes,links,pngMs -Average
}
```

Choose new output directories when repeating the comparison. A resumed run skips verified frames and reports only newly drawn ones. Keep a copy of the scene cache for each shoot. A fresh GPU layout can settle differently due to floating-point summation order.

## Read the report

`--stats FILE.json` is optional on `render`, `bake`, `strip` and `take`. An existing g3d statistics file at that path is replaced. Without the option, the renderer skips timer queries, occupancy tracking and draw-count readback.

- **Preparation.** `solveMs` includes replay verification. `graphMs` measures selection and classification. `layoutMs` includes spring preparation, GPU setup, compute passes and final position readback. A cache hit records `loadMs` instead. `graphics.layoutGpuMs` groups timestamp intervals into grid construction and force integration. `maxBinOccupancy` gives the busiest bucket at each iteration, including any spatial aliases.
- **Memory.** `peakWorkingSetBytes` is the peak resident process size. The graphics byte counts cover explicit GL buffer allocations and a nominal eight bytes per framebuffer sample for color and depth. Driver overhead, padding and shared GPU residency are device dependent. The bake buffers are freed before drawing.
- **Frames.** `gpuMs` records OpenGL timestamp intervals for filtering, sky, background nodes and links, route and readback. `gpuTotalMs` sums them. `readPixelsWallMs` measures the CPU wait for rendering and transfer and overlaps GPU time. `compositeMs` covers the flip, downsample and board. `pngMs` measures a single PNG encode, and is zero for strip tiles. `wallMs` includes drawing and encoding work for one frame. These times can overlap across frames.
- **Throughput.** `sequenceMs` and `framesPerSecond` measure the entire take loop, including verification, encoding, atomic file replacement and waiting for the last writer. `totalMs` includes preparation and setup. Profiling adds overhead. GPU timestamps include any queue stalls between marks.
- **Sampling.** Top-level counts describe the scene. Within `graphics`, `sampling` identifies the strategy, `samplingMs` measures selection and compaction once per renderer, and `uploadedNodes` and `uploadedLinks` count the result. With profiling enabled the CPU also counts `isolatedNodes` (no incident link) and `disconnectedNodes` (no undirected path to any solution node). These counts measure the entire [sample](SHOTS.md#sampling-connected-branches) before growth, opacity or camera culling. Their calculation is outside `samplingMs`.
- **Geometry.** Per-frame `nodes` and `links` count submitted background instances. `keptNodes` and `keptLinks` count candidates after the conservative filter, or are null if it did not run. They can include occluded geometry. The highlighted solution uses its own small draw calls.

## Measurements

Local Windows run on Intel Arc 140T, driver 32.0.101.9028. The baseline uses the Phase 4 algorithms with the same timestamp instrumentation. Each drawing comparison sampled ten frames at 960 × 540 with one sample per axis, one PNG writer, the full link set and the same cached positions on both runs. The cameras used [Classic 1 flyby](classic1-flyby.take.json) and [orbit](classic1-orbit.take.json) settings with the corresponding scene. Numbers are mean GPU milliseconds per frame, including readback. Device load and driver behavior can affect the results.

| Scene | Flyby before | Flyby after | Orbit before | Orbit after |
|---|---:|---:|---:|---:|
| Classic 1 · 10,000 | 2.31 | 2.11 | 3.22 | 2.41 |
| Classic 1 · 100,000 | 8.62 | 3.66 | 17.61 | 10.73 |
| Classic 2a · 1,000,000 | 33.46 | 14.02 | 101.24 | 57.10 |

For Classic 2a, disabling culling in the new renderer gave 21.32 ms on the same flyby. The full draw buffers went from 40.82 MB to 31.51 MB, plus 4.75 MB of scratch space when filtering. The separate route pass uses 114 positions. Tighter background strips reduce fragment work even on an orbit where the whole scene is visible.

| Layout only, GPU seconds | Iterations | Before | After |
|---|---:|---:|---:|
| Classic 1 · 100,000 | 400 | 9.50 | 0.63 |
| Classic 2a · 1,000,000 | 32 | 63.77 | 1.04 |
| Classic 2a · 1,000,000 | 400 | Unmeasured | 16.53 |

These are separate bakes with the same graph, seed and iteration count per row. The 32-iteration run measures the expensive initial phase. The flyby uses 400 iterations. On the full bake the new layout used 78.92 MB of GL buffers, with 524,288 buckets and a maximum occupancy of 725.

The supplied Classic 2a recipe rendered 720 frames at 1280 × 720 with 2× supersampling per axis and three output buffers in 19.0 seconds on a cache hit, excluding startup and MP4 encoding. The 20 sampled PNGs matched a single-writer run with culling disabled. A separate full-density 960 × 540 test showed occasional one-level differences in 8-bit color channels, including between repeated runs on the same GPU. Keep finished PNGs for exact reproduction.

## Implementation and checks

The [layout shader](../src/Graphs3D.Render.OpenGL/Shaders/layout.comp) counts positions, scans bucket sizes and scatters contiguous positions on the GPU. Each invocation checks nine runs of three adjacent bins. The wrapped stencil visits each local bin once. The distance test rejects far-away positions that share a bucket. Spring forces read one frozen position buffer, then a separate pass integrates velocities in place.

The [visibility shader](../src/Graphs3D.Render.OpenGL/Shaders/cull.comp) tests nodes and whole segments against the padded view, growth time and depth fade. A prefix scan compacts IDs in stable input order. Indirect draws avoid a CPU round trip. If more than a quarter of a stream survives, the GPU draws that full stream instead of overflowing the reserved space. Auto runs the filter on close views and growth shots with at least 16,384 positions. `--cull on` forces the test, and `--cull off` bypasses it. Link IDs use four bytes per pair through 65,536 positions and five bytes above that. Positions retain full float precision.

Run CPU tests anywhere the CLI builds. The second command explicitly selects a Windows desktop GPU test that checks the prefix scan, compares a layout step with direct all-pairs forces and verifies pixels for a crossing link and a growing scene.

```powershell
dotnet test src/Graphs3D.Cli.slnx -c Release
dotnet test src/Graphs3D.Cli.slnx -c Release --filter "FullyQualifiedName=Graphs3D.Tests.GpuScaleTests.ScanLayoutAndIndirectDrawing"
```
