namespace Graphs3D.Core.Sokoban;

/// <summary>Lower bounds for single-box travel and the best assignment of all crates to goals.</summary>
internal sealed class PushBounds
{
    public const int Impossible = int.MaxValue;
    private readonly int[,] distance;
    private readonly CellSet[][] blockedSquares;
    private readonly Dictionary<CellSet, int> cache = [];
    private readonly int count;
    private CellSet live;

    public PushBounds(SokobanGame game)
    {
        count = game.Goals.Count;
        distance = new int[game.Cells.Count, count + 1];
        int column = 0;
        foreach (int goal in game.Goals.Indices())
        {
            column++;
            for (int i = 0; i < game.Cells.Count; i++)
                distance[i, column] = Impossible;

            var queue = new Queue<int>();
            queue.Enqueue(goal);
            distance[goal, column] = 0;
            while (queue.TryDequeue(out int current))
            {
                live = live.Add(current);
                for (int d = 0; d < 4; d++)
                {
                    // Reverse a push. Both the preceding box square and the stance must exist.
                    int previous = game.Neighbor(current, d);
                    if (previous < 0 || game.Neighbor(previous, d) < 0 || distance[previous, column] != Impossible)
                        continue;
                    distance[previous, column] = distance[current, column] + 1;
                    queue.Enqueue(previous);
                }
            }
        }

        // If every non-wall cell of a 2x2 is occupied, no crate in it can move.
        // Squares consisting entirely of goals are harmless.
        blockedSquares = new CellSet[game.Cells.Count][];
        for (int i = 0; i < game.Cells.Count; i++)
        {
            var (x, y) = game.Cells[i];
            var squares = new List<CellSet>(4);
            for (int left = x - 1; left <= x; left++)
            for (int top = y - 1; top <= y; top++)
            {
                CellSet mask = default;
                for (int dx = 0; dx <= 1; dx++)
                for (int dy = 0; dy <= 1; dy++)
                {
                    int id = game.Id(new Cell(left + dx, top + dy));
                    if (id >= 0) mask = mask.Add(id);
                }
                if (mask.Intersect(game.Goals) != mask) squares.Add(mask);
            }
            blockedSquares[i] = squares.ToArray();
        }
    }

    public bool Deadlock(CellSet boxes, int movedTo)
    {
        if (!live.Contains(movedTo)) return true;
        foreach (var square in blockedSquares[movedTo])
            if (square.Intersect(boxes) == square) return true;
        return false;
    }

    public int Estimate(CellSet boxes)
    {
        if (cache.TryGetValue(boxes, out int cost)) return cost;
        return cache[boxes] = MinimumAssignment(boxes);
    }

    // Hungarian algorithm. Row and column zero are sentinels. An unreachable pair
    // has no edge, so even many cheap assignments cannot hide an impossible one.
    private int MinimumAssignment(CellSet boxes)
    {
        int size = count + 1;
        Span<int> work = count <= 64 ? stackalloc int[7 * size] : new int[7 * size];
        work.Clear();
        var rows = work[..size];
        var rowPrice = work.Slice(size, size);
        var colPrice = work.Slice(2 * size, size);
        var matched = work.Slice(3 * size, size);
        var previous = work.Slice(4 * size, size);
        var slack = work.Slice(5 * size, size);
        var visited = work.Slice(6 * size, size);

        for (int i = 1; i <= count; i++)
        {
            rows[i] = boxes.First;
            boxes = boxes.Remove(rows[i]);
            visited.Clear();
            slack.Fill(Impossible);
            matched[0] = i;
            int column = 0;
            do
            {
                visited[column] = 1;
                int row = matched[column];
                int delta = Impossible, next = 0;
                for (int j = 1; j <= count; j++)
                {
                    if (visited[j] != 0) continue;
                    int cost = distance[rows[row], j];
                    if (cost != Impossible)
                    {
                        int reduced = cost - rowPrice[row] - colPrice[j];
                        if (reduced < slack[j])
                        {
                            slack[j] = reduced;
                            previous[j] = column;
                        }
                    }
                    if (slack[j] < delta)
                    {
                        delta = slack[j];
                        next = j;
                    }
                }
                if (delta == Impossible) return Impossible;
                for (int j = 0; j <= count; j++)
                {
                    if (visited[j] != 0)
                    {
                        rowPrice[matched[j]] += delta;
                        colPrice[j] -= delta;
                    }
                    else if (slack[j] != Impossible)
                        slack[j] -= delta;
                }
                column = next;
            } while (matched[column] != 0);

            // Augment the matching along the path to the free column.
            while (column != 0)
            {
                matched[column] = matched[previous[column]];
                column = previous[column];
            }
        }
        return -colPrice[0];
    }
}
