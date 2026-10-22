namespace HeapTrail.Core;

public sealed record HeapType(string Name, string Module)
{
    public string Display => string.IsNullOrEmpty(Module) ? Name : $"{Name} · {Module}";
}
public sealed record HeapNode(int Type, long Size, ulong Address, int[] Children, bool Synthetic = false);
public sealed record TypeStat(HeapType Type, long Count, long Bytes);
public sealed record ComparisonRow(HeapType Type, long BeforeCount, long AfterCount, long BeforeBytes, long AfterBytes)
{
    public long CountDelta => AfterCount - BeforeCount;
    public long ByteDelta => AfterBytes - BeforeBytes;
    public string State => BeforeCount == 0 ? "New type" : AfterCount == 0 ? "Absent now" : ByteDelta > 0 || CountDelta > 0 ? "Growth" : ByteDelta < 0 || CountDelta < 0 ? "Decrease" : "Unchanged";
    public string Name => Type.Name;
    public string Module => Type.Module;
    public string BeforeSize => Format.Bytes(BeforeBytes);
    public string AfterSize => Format.Bytes(AfterBytes);
    public string DeltaSize => Format.SignedBytes(ByteDelta);
}

/// <summary>A graph of the observations in one capture. Node IDs are local to this graph.</summary>
public sealed class HeapGraph
{
    public const int MaxNodes = 2_000_000;
    public const int MaxEdges = 20_000_000;
    public HeapType[] Types { get; }
    public HeapNode[] Nodes { get; }
    public int Root { get; }
    public string Label { get; }
    public string Fingerprint { get; }
    public bool Sampled { get; }
    public string Warning { get; }
    private readonly int[] parents;
    private readonly int[] incomingOffsets;
    private readonly int[] incomingSources;
    public IReadOnlyList<TypeStat> Statistics { get; }
    public long TotalObjects => Statistics.Sum(s => s.Count);
    public long TotalBytes => Statistics.Sum(s => s.Bytes);

    public HeapGraph(HeapType[] types, HeapNode[] nodes, int root, string label = "Snapshot", string fingerprint = "", bool sampled = false, string warning = "", CancellationToken cancellation = default)
    {
        if (nodes.Length is 0 or > MaxNodes || root < 0 || root >= nodes.Length || types.Length is 0 or > MaxNodes)
            throw new InvalidDataException("The snapshot has an invalid or unsupported graph size/root.");
        Types = types; Nodes = nodes; Root = root; Label = label; Fingerprint = fingerprint; Sampled = sampled; Warning = warning;
        incomingOffsets = new int[nodes.Length + 1];
        var stats = new Dictionary<HeapType, (long Count, long Bytes)>();
        long edges = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var node = nodes[i];
            if (node.Type < 0 || node.Type >= types.Length || node.Size < 0) throw new InvalidDataException("Invalid node type or size.");
            edges += node.Children.Length;
            if (edges > MaxEdges) throw new InvalidDataException("The snapshot exceeds the 20 million reference limit.");
            foreach (int child in node.Children)
            {
                if (child < 0 || child >= nodes.Length) throw new InvalidDataException("Invalid graph reference.");
                incomingOffsets[child + 1]++;
            }
            if (!node.Synthetic)
            {
                var key = types[node.Type]; var previous = stats.GetValueOrDefault(key);
                stats[key] = (previous.Count + 1, checked(previous.Bytes + node.Size));
            }
        }
        for (int i = 1; i < incomingOffsets.Length; i++) incomingOffsets[i] += incomingOffsets[i - 1];
        incomingSources = new int[(int)edges];
        var next = (int[])incomingOffsets.Clone();
        for (int i = 0; i < nodes.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (int child in nodes[i].Children) incomingSources[next[child]++] = i;
        }
        // One shortest path in the captured directed graph, NOT a dominator tree.
        parents = new int[nodes.Length]; Array.Fill(parents, -1); parents[root] = root;
        var queue = new Queue<int>(); queue.Enqueue(root);
        while (queue.TryDequeue(out int node))
        {
            cancellation.ThrowIfCancellationRequested();
            foreach (int child in nodes[node].Children)
                if (parents[child] == -1) { parents[child] = node; queue.Enqueue(child); }
        }
        Statistics = stats.Select(s => new TypeStat(s.Key, s.Value.Count, s.Value.Bytes)).OrderByDescending(s => s.Bytes).ThenBy(s => s.Type.Name, StringComparer.Ordinal).ToArray();
    }

    public IEnumerable<int> Incoming(int node)
    {
        CheckIndex(node);
        for (int i = incomingOffsets[node]; i < incomingOffsets[node + 1]; i++) yield return incomingSources[i];
    }
    public int IncomingCount(int node) { CheckIndex(node); return incomingOffsets[node + 1] - incomingOffsets[node]; }
    public int[] PathFromRoot(int target)
    {
        CheckIndex(target);
        if (parents[target] < 0) return [];
        var path = new List<int>();
        for (int at = target; ; at = parents[at]) { path.Add(at); if (at == Root) break; }
        path.Reverse(); return path.ToArray();
    }
    public IEnumerable<int> Instances(HeapType type) => Enumerable.Range(0, Nodes.Length).Where(i => !Nodes[i].Synthetic && Types[Nodes[i].Type] == type);
    private void CheckIndex(int node) { if (node < 0 || node >= Nodes.Length) throw new ArgumentOutOfRangeException(nameof(node)); }
    public static ComparisonRow[] Compare(HeapGraph before, HeapGraph after)
    {
        var left = before.Statistics.ToDictionary(s => s.Type);
        var right = after.Statistics.ToDictionary(s => s.Type);
        return left.Keys.Union(right.Keys).Select(type => new ComparisonRow(type,
            left.GetValueOrDefault(type)?.Count ?? 0, right.GetValueOrDefault(type)?.Count ?? 0,
            left.GetValueOrDefault(type)?.Bytes ?? 0, right.GetValueOrDefault(type)?.Bytes ?? 0))
            .OrderByDescending(r => r.ByteDelta).ThenByDescending(r => r.CountDelta).ThenBy(r => r.Type.Name, StringComparer.Ordinal).ToArray();
    }
}
public static class Format
{
    public static string Bytes(long value)
    {
        double n = value; string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        int unit = 0; while (Math.Abs(n) >= 1024 && unit < units.Length - 1) { n /= 1024; unit++; }
        return $"{n:0.##} {units[unit]}";
    }
    public static string SignedBytes(long value) => value > 0 ? "+" + Bytes(value) : Bytes(value);
}
