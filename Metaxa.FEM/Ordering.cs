namespace Metaxa.FEM;

/// <summary>Reverse Cuthill–McKee ordering of a symmetric pattern.</summary>
public static class Ordering
{
    /// <summary>
    /// The new number of each row: breadth-first search from a pseudo-peripheral row of each component, neighbours by
    /// increasing degree, then reversed. Rows of the pattern without other entries just keep their place in the sequence.
    /// </summary>
    public static int[] ReverseCuthillMcKee(int n, int[] rowStart, int[] columns)
    {
        var degree = new int[n];
        for (int i = 0; i < n; i++) degree[i] = rowStart[i + 1] - rowStart[i] - 1;

        var order = new int[n];          // visiting order
        var visited = new bool[n];
        var level = new int[n];
        int count = 0;
        var neighbours = new List<int>();

        for (int seed = 0; seed < n; seed++)
        {
            if (visited[seed]) continue;
            int start = PseudoPeripheral(seed, rowStart, columns, degree, level);

            int head = count;
            order[count++] = start;
            visited[start] = true;
            while (head < count)
            {
                int v = order[head++];
                neighbours.Clear();
                for (int k = rowStart[v]; k < rowStart[v + 1]; k++)
                {
                    int w = columns[k];
                    if (!visited[w]) { visited[w] = true; neighbours.Add(w); }
                }
                neighbours.Sort((a, b) => degree[a] != degree[b] ? degree[a].CompareTo(degree[b]) : a.CompareTo(b));
                foreach (int w in neighbours) order[count++] = w;
            }
        }

        var newIndex = new int[n];
        for (int k = 0; k < n; k++) newIndex[order[k]] = n - 1 - k;
        return newIndex;
    }

    /// <summary>A row far from the others in its component: repeated breadth-first search to the farthest row of least degree.</summary>
    private static int PseudoPeripheral(int seed, int[] rowStart, int[] columns, int[] degree, int[] level)
    {
        int start = seed, eccentricity = -1;
        var queue = new List<int>();
        for (int round = 0; round < 5; round++)
        {
            // BFS from start (level -1 = not reached); the touched rows are reset afterwards
            queue.Clear();
            queue.Add(start);
            level[start] = 1;
            for (int head = 0; head < queue.Count; head++)
            {
                int v = queue[head];
                for (int k = rowStart[v]; k < rowStart[v + 1]; k++)
                {
                    int w = columns[k];
                    if (level[w] == 0) { level[w] = level[v] + 1; queue.Add(w); }
                }
            }
            int far = level[queue[^1]];
            int best = queue[^1];
            foreach (int v in queue)
                if (level[v] == far && degree[v] < degree[best]) best = v;
            foreach (int v in queue) level[v] = 0;
            if (far <= eccentricity) break;
            eccentricity = far;
            start = best;
        }
        return start;
    }
}
