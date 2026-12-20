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
    // Flat reverse adjacency avoids a list and a backing array per position.
    // Count into ends, then decrement each end into its own start offset.
    internal static (int[] Offsets, int[] Parents) Incoming<TMove>(int nodes, IReadOnlyList<Edge<TMove>> edges)
    {
        var offsets = new int[nodes + 1];
        foreach (var edge in edges) offsets[edge.To]++;
        for (int i = 1; i < offsets.Length; i++) offsets[i] += offsets[i - 1];
        var parents = new int[edges.Count];
        foreach (var edge in edges) parents[--offsets[edge.To]] = edge.From;
        return (offsets, parents);
    }

    public static GameGraph<TState, TMove> Build<TState, TMove>(
        IGame<TState, TMove> game, Func<TState, bool> isGoal, int maxNodes,
        IReadOnlyList<TState>? route = null, CancellationToken cancellationToken = default,
        bool expandFromRoute = false, int maxSideMoves = int.MaxValue, Func<TState, bool>? deadEnd = null,
        int? radius = null, bool terminalLosses = false)
        where TState : notnull
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxNodes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSideMoves);
        route ??= [];
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if ((radius.HasValue || terminalLosses) && (!expandFromRoute || route.Count == 0))
            throw new ArgumentException("Route limits require a solution neighborhood.");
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

        // All solution states form layer zero. This is directed push distance
        // from the closest solution state, independent of depth from the root.
        int layer = 0, frontier = nodes.Count;
        int boundary = radius == 0 ? 0 : int.MaxValue;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (i == frontier)
            {
                layer++;
                frontier = nodes.Count;
                if (layer == radius) boundary = i;
            }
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
                    if ((nodes.Count + reserved.Count >= maxNodes || added >= maxSideMoves || layer >= radius)
                        && !reserved.Contains(target))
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
        var (incoming, parents) = Incoming(nodes.Count, edges);
        ReadOnlySpan<int> ParentsOf(int child) => parents.AsSpan(incoming[child], incoming[child + 1] - incoming[child]);

        var routeIds = route.Select(state => ids[state]).ToArray();
        for (int i = 1; i < routeIds.Length; i++)
            if (!ParentsOf(routeIds[i]).Contains(routeIds[i - 1]))
                throw new ArgumentException($"Missing directed move at route index {i}.", nameof(route));

        // Omitted branches leave the result unknown unless there is a proof.
        // Resolve reachability before clipping so closed losing components
        // become leaves as well as positions caught by the cheap deadlock test.
        MarkAncestors(Reachability.Reachable, n => isGoal(n.State));
        MarkAncestors(Reachability.Unknown, n => n.HasOmittedMoves && deadEnd?.Invoke(n.State) != true);
        if (terminalLosses)
        {
            if (routeIds.Any(i => nodes[i].Goal == Reachability.Unreachable))
                throw new ArgumentException("Cannot clip a losing position on the supplied route.");
            var keep = new bool[nodes.Count];
            foreach (int id in routeIds) keep[id] = true;
            int write = 0;
            for (int i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                // Edges are in frontier order. A shared losing leaf can lose its
                // shortest path when we trim a losing parent. The last layer
                // may still link within the retained set, never add a new leaf.
                if (nodes[edge.From].Goal == Reachability.Unreachable ||
                    (edge.From >= boundary && !keep[edge.To]))
                {
                    if (!nodes[edge.From].HasOmittedMoves)
                        nodes[edge.From] = nodes[edge.From] with { HasOmittedMoves = true };
                    continue;
                }
                keep[edge.To] = true;
                edges[write++] = edge;
            }
            edges.RemoveRange(write, edges.Count - write);
            var map = new int[nodes.Count];
            write = 0;
            for (int i = 0; i < nodes.Count; i++)
                if (keep[i])
                {
                    map[i] = write;
                    nodes[write++] = nodes[i];
                }
            nodes.RemoveRange(write, nodes.Count - write);
            for (int i = 0; i < edges.Count; i++)
                edges[i] = edges[i] with { From = map[edges[i].From], To = map[edges[i].To] };
            for (int i = 0; i < routeIds.Length; i++) routeIds[i] = map[routeIds[i]];
        }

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
