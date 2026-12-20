# Game Trees visualisations in 3D
Visualising various graphs in 3D with OpenGL and shaders
Video: https://www.youtube.com/watch?v=R3RS3uwOxDk

## Sokoban CLI

The [standalone .NET 10 CLI](src/Graphs3D.Cli/README.md) solves levels and exports directed
graphs on the CPU. Use OpenGL 4.5 for a still or [animate a JSON recipe](examples/README.md)
as a sequence of numbered PNGs. Fly past solution nodes on a spline, watch the graph
expand, follow the solution with a synchronized board, or orbit the scene.
All four shots can share one cached layout. The [large graph guide](examples/PERFORMANCE.md)
covers a million-position Classic 2a flyby, GPU timings and culling.

```powershell
dotnet run -c Release --project src/Graphs3D.Cli -- solve online45 --out runs/online45
dotnet run -c Release --project src/Graphs3D.Cli -- render online45 --seed 31 --push 8 --yaw 22 --pitch -18 --out runs/phase2/online45-overview.png
dotnet run -c Release --project src/Graphs3D.Cli -- take examples/online45-follow.take.json --out runs/follow
dotnet run -c Release --project src/Graphs3D.Cli -- strip examples/classic1-flyby.take.json --out runs/flyby-strip.png
```

| Online 45 · push 8 | Classic 1 · push 45 |
|---|---|
| ![Complete Online 45 graph](img/cli/online45-overview.png) | ![Following the Classic 1 solution](img/cli/classic1-follow.png) |

The original OpenGL explorer remains in `src/Graphs3D.sln`.

## Shots

| <p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/bd5e683726d086300d557ddd5cd29a17f9ca9616/img/sokoban.gif" /><br/></p> | <p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/bd5e683726d086300d557ddd5cd29a17f9ca9616/img/sokoban2.gif" /><br/></p> |
|---|---|


<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/klotski1.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/klotski2.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/sokoban1.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/sokoban2.png" /></p>
