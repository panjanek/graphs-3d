#:project ../../src/Graphs3D.Core/Graphs3D.Core.csproj

using Graphs3D.Core;
using Graphs3D.Core.Sokoban;

// CPU-only survey. Supply numeric headings as printed in the level pack.
bool alternatives = args.Length == 5 && args[4] == "--alternatives";
if ((!alternatives && args.Length != 4) || !int.TryParse(args[1], out int first) || first < 0 ||
    !int.TryParse(args[2], out int last) || last < first ||
    !int.TryParse(args[3], out int budget) || budget <= 0)
{
    Console.Error.WriteLine("Usage: dotnet run --file examples/levels/Survey.cs -- PACK FIRST LAST MAX_EXPANDED [--alternatives]");
    return 1;
}

Console.WriteLine("Puzzle,Status,Expanded,Pushes,Nodes,Red,Unknown,ForcedWithTrap,NarrowStart,NarrowLength" +
    (alternatives ? ",Split,Rejoin,Span,Split2,Rejoin2,Span2" : ""));
for (long label = first; label <= last; label++)
{
    var game = Levels.LoadPuzzle(args[0], (int)label);
    var result = SokobanSolver.Solve(game, budget);
    string prefix = $"{label},{result.Status},{result.Expanded}";
    if (!result.Solved)
    {
        Console.WriteLine(prefix + new string(',', alternatives ? 13 : 7));
        continue;
    }

    var replay = Replay.FromPushes(game, result.Moves);
    var graph = GraphBuilder.Build(game, game.IsTerminal, 100000, replay.Positions,
        expandFromRoute: true, deadEnd: game.CreateDeadlockTest(), terminalLosses: true);
    var outs = graph.Edges.Where(e => e.From < graph.Route.Count).ToLookup(e => e.From);
    int forced = 0, start = 0, run = 0, longest = 0;
    for (int i = 0; i < replay.Pushes; i++)
    {
        int id = graph.Route[i];
        var choices = outs[id];
        int red = choices.Count(e => graph.Nodes[e.To].Goal == Reachability.Unreachable);
        // Count unknown moves as possible escapes. Skip incomplete decisions.
        int possible = choices.Count() - red;
        if (graph.Nodes[id].HasOmittedMoves || red == 0 || possible > 2)
        {
            run = 0;
            continue;
        }
        if (possible == 1) forced++;
        if (++run > longest)
        {
            longest = run;
            start = i + 1 - run;
        }
    }

    int losses = graph.Nodes.Count(n => n.Goal == Reachability.Unreachable);
    int unknown = graph.Nodes.Count(n => n.Goal == Reachability.Unknown);
    string row = $"{prefix},{replay.Pushes},{graph.Nodes.Count},{losses},{unknown},{forced},{start},{longest}";
    if (alternatives)
    {
        var paths = WinningPaths.Find(graph, count: 2, separation: Position.BoxDifference);
        for (int i = 0; i < 2; i++)
            row += i < paths.Length ? $",{paths[i].Split},{paths[i].Rejoin},{paths[i].Rejoin - paths[i].Split}" : ",,,";
    }
    Console.WriteLine(row);
}
return 0;
