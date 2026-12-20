namespace Graphs3D.Core.Sokoban;

public enum SolveMode { Auto, Optimal }
public enum SolveStatus { Optimal, Feasible, Unsolvable, BudgetExceeded }

public sealed record SolveResult(SolveStatus Status, int Expanded, int Discovered, IReadOnlyList<Push> Moves)
{
    public bool Solved => Status is SolveStatus.Optimal or SolveStatus.Feasible;
}

public static class SokobanSolver
{
    private readonly record struct Entry(Position State, int Cost, int Parent, Push Move);

    public static SolveResult Solve(SokobanGame game, int maxExpanded = 500_000, SolveMode mode = SolveMode.Auto,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxExpanded);
        cancellationToken.ThrowIfCancellationRequested();
        if (game.IsTerminal(game.Initial)) return new(SolveStatus.Optimal, 0, 1, []);

        var bounds = new PushBounds(game);
        if (game.Initial.Boxes.Indices().Any(id => bounds.Deadlock(game.Initial.Boxes, id)))
            return new(SolveStatus.Unsolvable, 0, 1, []);

        // Bound speculative work. An unsuccessful restricted search proves nothing.
        if (mode == SolveMode.Auto && GoalRoom.Detect(game) is { } room)
        {
            var fast = Search(game, bounds, Math.Min(10_000, maxExpanded), room, cancellationToken);
            if (fast.Solved) return fast;
            var exact = Search(game, bounds, maxExpanded - fast.Expanded, null, cancellationToken);
            return exact with { Expanded = fast.Expanded + exact.Expanded, Discovered = fast.Discovered + exact.Discovered };
        }
        return Search(game, bounds, maxExpanded, null, cancellationToken);
    }

    private static SolveResult Search(SokobanGame game, PushBounds bounds, int limit, GoalRoom? room,
        CancellationToken cancellationToken)
    {
        // Immutable entries preserve the actual predecessor chain when a state is reopened.
        var entries = new List<Entry>();
        var best = new Dictionary<Position, int>();
        var queue = new PriorityQueue<int, (int Score, int Estimate, int InsertionOrder)>();
        int expanded = 0;

        void Offer(Position state, int cost, int parent, Push move)
        {
            if (best.TryGetValue(state, out int old) && (room != null || old <= cost)) return;
            int estimate = bounds.Estimate(state.Boxes);
            if (estimate == PushBounds.Impossible) return;
            int id = entries.Count;
            best[state] = cost;
            entries.Add(new(state, cost, parent, move));
            int score = room == null ? cost + estimate
                : cost + 2 * estimate - 10 * state.Boxes.Intersect(room.Mask).Count;
            queue.Enqueue(id, (score, estimate, id));
        }

        Offer(game.Initial, 0, -1, default);
        while (queue.TryDequeue(out int id, out _))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[id];
            if (best[entry.State] != entry.Cost) continue;
            if (game.IsTerminal(entry.State))
            {
                var moves = new Push[entry.Cost];
                for (int i = moves.Length - 1; i >= 0; i--)
                {
                    moves[i] = entries[id].Move;
                    id = entries[id].Parent;
                }
                return new(room == null ? SolveStatus.Optimal : SolveStatus.Feasible, expanded, best.Count, moves);
            }
            if (expanded >= limit) return new(SolveStatus.BudgetExceeded, expanded, best.Count, []);
            expanded++;

            var boxes = entry.State.Boxes;
            var (movable, forced) = room?.Restrict(game, boxes) ?? (boxes, null);
            foreach (var (move, destination) in game.Pushes(entry.State))
            {
                if (!movable.Contains(move.Box) || (forced.HasValue && move.Direction != forced)) continue;
                var after = boxes.Remove(move.Box).Add(destination);
                if (bounds.Deadlock(after, destination)) continue;
                Offer(game.Canonical(after, move.Box), entry.Cost + 1, id, move);
            }
        }
        return new(SolveStatus.Unsolvable, expanded, best.Count, []);
    }
}
