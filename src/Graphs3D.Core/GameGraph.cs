namespace Graphs3D.Core;

public enum Reachability { Reachable, Unreachable, Unknown }

public sealed record GraphNode<TState>(TState State, int Depth, bool HasOmittedMoves, Reachability Goal);
public readonly record struct Edge<TMove>(int From, int To, TMove Move);

public sealed record GameGraph<TState, TMove>(
    IReadOnlyList<GraphNode<TState>> Nodes, IReadOnlyList<Edge<TMove>> Edges, IReadOnlyList<int> Route)
{
    public bool Complete => !Nodes.Any(n => n.HasOmittedMoves);
}

/// <summary>Explore actual game moves independently of the solver's pruning and search order.</summary>
public static class GraphBuilder
{
    public static GameGraph<TState, TMove> Build<TState, TMove>(
        IGame<TState, TMove> game, Func<TState, bool> isGoal, int maxNodes,
        IReadOnlyList<TState>? route = null, CancellationToken cancellationToken = default)
        where TState : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxNodes, 1);
        route ??= [];
        if (route.Count > 0 && !EqualityComparer<TState>.Default.Equals(route[0], game.Initial))
            throw new ArgumentException("The route must begin at the initial position.", nameof(route));

        // Reserve capacity for every remaining route position, keeping breadth-first IDs.
        var reserved = route.ToHashSet();
        if (reserved.Count > maxNodes)
            throw new ArgumentException($"The solution needs {reserved.Count} nodes. Increase the graph limit.");
        var ids = new Dictionary<TState, int>();
        var nodes = new List<GraphNode<TState>>();
        var edges = new List<Edge<TMove>>();
        var incoming = new List<List<int>>();

        int Add(TState state, int depth)
        {
            reserved.Remove(state);
            int id = nodes.Count;
            ids.Add(state, id);
            nodes.Add(new(state, depth, false, Reachability.Unreachable));
            incoming.Add([]);
            return id;
        }

        Add(game.Initial, 0);
        for (int i = 0; i < nodes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = nodes[i];
            if (game.IsTerminal(node.State)) continue;
            foreach (var (move, target) in game.Successors(node.State))
            {
                if (!ids.TryGetValue(target, out int id))
                {
                    if (nodes.Count + reserved.Count >= maxNodes && !reserved.Contains(target))
                    {
                        if (!nodes[i].HasOmittedMoves)
                            nodes[i] = node with { HasOmittedMoves = true };
                        continue;
                    }
                    id = Add(target, node.Depth + 1);
                }
                edges.Add(new(i, id, move));
                incoming[id].Add(i);
            }
        }

        if (reserved.Count != 0) throw new ArgumentException("Unreachable route position.", nameof(route));
        var routeIds = route.Select(state => ids[state]).ToArray();
        for (int i = 1; i < routeIds.Length; i++)
            if (!incoming[routeIds[i]].Contains(routeIds[i - 1]))
                throw new ArgumentException($"Missing directed move at route index {i}.", nameof(route));

        // Known wins take precedence over missing branches. A closed component
        // with no path to either kind of seed is provably unable to reach a goal.
        MarkAncestors(Reachability.Reachable, n => isGoal(n.State));
        MarkAncestors(Reachability.Unknown, n => n.HasOmittedMoves);
        return new(nodes, edges, routeIds);

        void MarkAncestors(Reachability label, Func<GraphNode<TState>, bool> seed)
        {
            var queue = new Queue<int>();
            void Mark(int id)
            {
                if (nodes[id].Goal != Reachability.Unreachable) return;
                nodes[id] = nodes[id] with { Goal = label };
                queue.Enqueue(id);
            }

            for (int i = 0; i < nodes.Count; i++)
                if (seed(nodes[i])) Mark(i);
            while (queue.TryDequeue(out int child))
                foreach (int parent in incoming[child]) Mark(parent);
        }
    }
}
