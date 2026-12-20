namespace Graphs3D.Core;

/// <summary>A replacement segment, including both shared endpoints. Indices count moves from the start.</summary>
public sealed record WinningSegment(int Split, int Rejoin, int[] Nodes);

public static class WinningPaths
{
    /// <summary>
    /// Find long, internally disjoint alternatives within a directed game graph.
    /// Each replaces part of the supplied winning route with no more moves.
    /// </summary>
    public static WinningSegment[] Find<TState, TMove>(GameGraph<TState, TMove> graph,
        int count = 1, int minSpan = 3, int from = 0, int? to = null,
        Func<TState, TState, int>? separation = null, CancellationToken token = default)
    {
        int n = graph.Nodes.Count, end = to ?? graph.Route.Count - 1;
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(minSpan, 2);
        if (from < 0 || from > end || end >= graph.Route.Count)
            throw new ArgumentOutOfRangeException(nameof(from), "Invalid solution interval.");
        token.ThrowIfCancellationRequested();
        if (end - from < minSpan) return [];

        var rank = new int[n];
        Array.Fill(rank, -1);
        for (int i = 0; i < graph.Route.Count; i++) rank[graph.Route[i]] = i;

        // The layout's undirected springs cannot tell us which pushes are legal.
        var (offsets, parents) = GraphBuilder.Incoming(n, graph.Edges);

        var distance = new int[n];
        var join = new int[n];
        var next = new int[n];
        var score = new long[n];
        var queue = new Queue<int>();
        var paths = new List<WinningSegment>();
        while (paths.Count < count)
        {
            Array.Fill(distance, int.MaxValue);
            foreach (var path in paths)
                for (int i = 1; i < path.Nodes.Length - 1; i++)
                    distance[path.Nodes[i]] = -1; // Exclude previously selected interiors.

            int bestFrom = -1, bestChild = -1, span = minSpan;
            // Reverse BFS. Introduce each possible rejoin at the cost of its
            // remaining primary suffix. Never pass through a route vertex.
            for (int step = end; step > from; step--)
            {
                token.ThrowIfCancellationRequested();
                int anchor = graph.Route[step];
                join[anchor] = step;
                queue.Enqueue(anchor);
                int depth = end - step + 1;
                for (int k = queue.Count; k > 0; k--)
                {
                    if ((k & 4095) == 0) token.ThrowIfCancellationRequested();
                    int child = queue.Dequeue();
                    for (int p = offsets[child]; p < offsets[child + 1]; p++)
                    {
                        int id = parents[p], split = rank[id];
                        if (split >= 0)
                        {
                            if (rank[child] >= 0 || split < from || split >= step) continue;
                            int length = join[child] - split;
                            if (length > span || (length == span && (bestChild < 0 || score[child] > score[bestChild])))
                                (bestFrom, bestChild, span) = (split, child, length);
                            continue;
                        }
                        if (step == from + 1 || distance[id] < depth) continue;
                        // Equal-cost paths prefer a later rejoin, then a greater
                        // difference from the primary states at matching steps.
                        long value = score[child] + (separation?.Invoke(graph.Nodes[id].State,
                            graph.Nodes[graph.Route[step - 1]].State) ?? 0);
                        if (distance[id] == depth)
                        {
                            if (join[child] < join[id] || (join[child] == join[id] && value <= score[id])) continue;
                        }
                        else queue.Enqueue(id);
                        distance[id] = depth;
                        join[id] = join[child];
                        next[id] = child;
                        score[id] = value;
                    }
                }
            }
            if (bestChild < 0) break;
            var ids = new List<int> { graph.Route[bestFrom] };
            int current = bestChild;
            while (rank[current] < 0)
            {
                ids.Add(current);
                current = next[current];
            }
            ids.Add(current);
            paths.Add(new(bestFrom, rank[current], ids.ToArray()));
            queue.Clear();
        }
        return paths.ToArray();
    }
}
