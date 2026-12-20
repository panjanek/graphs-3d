# Game Trees visualisations in 3D
Visualising various graphs in 3D with OpenGL and shaders
Video: https://www.youtube.com/watch?v=R3RS3uwOxDk

## Sokoban CLI

The [standalone .NET 10 CLI](src/Graphs3D.Cli/README.md) solves levels, verifies every walk
and push, and exports a directed position graph for future flybys. It runs without a GPU.

```powershell
dotnet run -c Release --project src/Graphs3D.Cli -- solve online45 --out runs/online45
```

The original OpenGL explorer remains in `src/Graphs3D.sln`.

## Shots

| <p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/bd5e683726d086300d557ddd5cd29a17f9ca9616/img/sokoban.gif" /><br/></p> | <p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/bd5e683726d086300d557ddd5cd29a17f9ca9616/img/sokoban2.gif" /><br/></p> |
|---|---|


<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/klotski1.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/klotski2.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/sokoban1.png" /></p>
<p align="center"><img src="https://github.com/panjanek/graphs-3d/blob/ef1e54ee144c192d1c9da7da1161c969b0c561b6/img/sokoban2.png" /></p>
