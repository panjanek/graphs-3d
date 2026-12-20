namespace Graphs3D.Core.Sokoban;

public readonly record struct Cell(int X, int Y)
{
    internal Cell Step(char direction) => direction switch
    {
        'L' => new(X - 1, Y),
        'R' => new(X + 1, Y),
        'U' => new(X, Y - 1),
        'D' => new(X, Y + 1),
        _ => throw new ArgumentOutOfRangeException(nameof(direction))
    };
}

internal static class Direction
{
    // Adjacent pairs are opposites. This order also breaks ties for walks and pushes.
    public const string All = "LRUD";
}

public readonly record struct Push(int Box, char Direction);
public readonly record struct Position(CellSet Boxes, int Region)
{
    /// <summary>Crates occupying different squares in two positions on the same board.</summary>
    public static int BoxDifference(Position a, Position b) => a.Boxes.Count - a.Boxes.Intersect(b.Boxes).Count;
}

public sealed class SokobanGame : IGame<Position, Push>
{
    private readonly int[,] neighbors;
    private readonly Dictionary<Cell, int> ids = [];

    public IReadOnlyList<string> Rows { get; }
    public IReadOnlyList<Cell> Cells { get; }
    public int Player { get; }
    public CellSet Goals { get; }
    public Position Initial { get; }

    internal SokobanGame(IReadOnlyList<string> rows, Cell[] cells, Cell player)
    {
        Rows = rows;
        Cells = Array.AsReadOnly(cells);
        CellSet boxes = default;
        for (int i = 0; i < cells.Length; i++)
        {
            var p = cells[i];
            ids.Add(p, i);
            var tile = rows[p.Y][p.X];
            if (tile is '*' or '+') boxes = boxes.Add(i);
            if (tile is '.' or '+') Goals = Goals.Add(i);
        }
        if (boxes.IsEmpty || boxes.Count != Goals.Count)
            throw new InvalidDataException("A level must have equally many crates and goals, at least one of each.");

        neighbors = new int[cells.Length, 4];
        for (int i = 0; i < cells.Length; i++)
        for (int d = 0; d < 4; d++)
            neighbors[i, d] = Id(cells[i].Step(Direction.All[d]));

        Player = ids[player];
        Initial = Canonical(boxes, Player);
    }

    internal int Id(Cell cell) => ids.GetValueOrDefault(cell, -1);
    internal int Neighbor(int cell, int direction) => neighbors[cell, direction];
    internal Position Canonical(CellSet boxes, int player) => new(boxes, Reachable(boxes, player).First);
    public bool IsTerminal(Position state) => state.Boxes == Goals;

    /// <summary>Recognize dead squares and frozen groups for one-step dead-end branches.</summary>
    public Func<Position, bool> CreateDeadlockTest()
    {
        var bounds = new PushBounds(this);
        return state => state.Boxes.Indices().Any(id => bounds.Deadlock(state.Boxes, id));
    }

    private CellSet Reachable(CellSet boxes, int start)
    {
        Span<int> stack = Cells.Count <= 256 ? stackalloc int[Cells.Count] : new int[Cells.Count];
        stack[0] = start;
        int count = 1;
        var visited = new CellSet().Add(start);
        while (count > 0)
        {
            int p = stack[--count];
            for (int d = 0; d < 4; d++)
            {
                int next = neighbors[p, d];
                if (next < 0 || boxes.Contains(next) || visited.Contains(next)) continue;
                visited = visited.Add(next);
                stack[count++] = next;
            }
        }
        return visited;
    }

    // The full graph includes pushes into deadlocks. Search can reject them before
    // doing another flood fill to canonicalize the successor.
    internal IEnumerable<(Push Move, int Destination)> Pushes(Position state)
    {
        if (IsTerminal(state)) yield break;
        var reached = Reachable(state.Boxes, state.Region);
        foreach (int box in state.Boxes.Indices())
        for (int d = 0; d < 4; d++)
        {
            int destination = neighbors[box, d];
            if (destination >= 0 && !state.Boxes.Contains(destination) && reached.Contains(neighbors[box, d ^ 1]))
                yield return (new Push(box, Direction.All[d]), destination);
        }
    }

    public IEnumerable<Transition<Position, Push>> Successors(Position state)
    {
        foreach (var (move, destination) in Pushes(state))
        {
            var boxes = state.Boxes.Remove(move.Box).Add(destination);
            yield return new(move, Canonical(boxes, move.Box));
        }
    }
}
