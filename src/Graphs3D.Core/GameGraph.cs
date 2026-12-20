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
        IReadOnlyList<TState>? route = null, CancellationToken cancellationToken = default,
        bool expandFromRoute = false, int maxSideMoves = int.MaxValue, Func<TState, bool>? deadEnd = null)
        where TState : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxNodes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSideMoves);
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

        int Add(TState state, int depth)
        {
            reserved.Remove(state);
            int id = nodes.Count;
            ids.Add(state, id);
            nodes.Add(new(state, depth, false, Reachability.Unreachable));
            return id;
        }

        Add(game.Initial, 0);
        // A camera following the solution needs side branches at late pushes too.
        // Seed the entire route as the first breadth-first frontier for this view.
        if (expandFromRoute)
            foreach (var state in route)
                if (!ids.ContainsKey(state)) Add(state, int.MaxValue);

        for (int i = 0; i < nodes.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = nodes[i];
            if (game.IsTerminal(node.State)) continue;
            if (deadEnd?.Invoke(node.State) == true)
            {
                if (game.Successors(node.State).Any()) nodes[i] = node with { HasOmittedMoves = true };
                continue;
            }
            int added = 0;
            foreach (var (move, target) in game.Successors(node.State))
            {
                if (!ids.TryGetValue(target, out int id))
                {
                    if ((nodes.Count + reserved.Count >= maxNodes || added >= maxSideMoves) && !reserved.Contains(target))
                    {
                        if (!nodes[i].HasOmittedMoves)
                            nodes[i] = node with { HasOmittedMoves = true };
                        continue;
                    }
                    if (!reserved.Contains(target)) added++;
                    id = Add(target, expandFromRoute ? int.MaxValue : node.Depth + 1);
                }
                edges.Add(new(i, id, move));
            }
        }

        if (reserved.Count != 0) throw new ArgumentException("Unreachable route position.", nameof(route));
        // Flat reverse adjacency avoids a list and a backing array per position.
        // Count into ends, then decrement each end into its own start offset.
        var incoming = new int[nodes.Count + 1];
        foreach (var edge in edges) incoming[edge.To]++;
        for (int i = 1; i < incoming.Length; i++) incoming[i] += incoming[i - 1];
        var parents = new int[edges.Count];
        foreach (var edge in edges) parents[--incoming[edge.To]] = edge.From;
        ReadOnlySpan<int> ParentsOf(int child) => parents.AsSpan(incoming[child], incoming[child + 1] - incoming[child]);

        var routeIds = route.Select(state => ids[state]).ToArray();
        for (int i = 1; i < routeIds.Length; i++)
            if (!ParentsOf(routeIds[i]).Contains(routeIds[i - 1]))
                throw new ArgumentException($"Missing directed move at route index {i}.", nameof(route));

        if (expandFromRoute)
        {
            // Discovery order is now distance from the route. Depth still means
            // shortest directed distance from the root within the exported graph.
            var offsets = new int[nodes.Count + 1];
            foreach (var edge in edges) offsets[edge.From + 1]++;
            for (int i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];
            var queue = new Queue<int>();
            queue.Enqueue(0);
            while (queue.TryDequeue(out int id))
                for (int e = offsets[id]; e < offsets[id + 1]; e++)
                {
                    int child = edges[e].To;
                    if (nodes[child].Depth != int.MaxValue) continue;
                    nodes[child] = nodes[child] with { Depth = nodes[id].Depth + 1 };
                    queue.Enqueue(child);
                }
        }

        // Known wins take precedence over missing branches. A closed component
        // with no path to either kind of seed is provably unable to reach a goal.
        MarkAncestors(Reachability.Reachable, n => isGoal(n.State));
        MarkAncestors(Reachability.Unknown, n => n.HasOmittedMoves && deadEnd?.Invoke(n.State) != true);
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
                foreach (int parent in ParentsOf(child)) Mark(parent);
        }
    }
}
