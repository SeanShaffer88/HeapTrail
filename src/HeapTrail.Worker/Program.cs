using System.Security.Cryptography;
using Graphs;
using HeapTrail.Core;

if (args.Length != 2) { Console.Error.WriteLine("Usage: HeapTrail.Worker input.gcdump output.htgraph"); return 2; }
try
{
    var info = new FileInfo(args[0]);
    if (!info.Exists || info.Length is < 1 or > 268_435_456) throw new InvalidDataException("Choose a non-empty .gcdump file up to 256 MiB.");
    string Hash() { using var file = File.OpenRead(args[0]); return Convert.ToHexString(SHA256.HashData(file)); }
    var hash = Hash();
    Console.WriteLine("Reading .gcdump with Microsoft diagnostics…");
    var dump = new GCHeapDump(args[0]); var graph = dump.MemoryGraph;
    int count = (int)graph.NodeIndexLimit;
    if (count is < 1 or > HeapGraph.MaxNodes) throw new InvalidDataException("This release supports snapshots with up to 2 million graph nodes.");
    var types = new List<HeapType>(); var typeMap = new Dictionary<NodeTypeIndex, int>();
    var nodes = new HeapNode[count]; var nodeStorage = graph.AllocNodeStorage(); var typeStorage = graph.AllocTypeNodeStorage();
    long edges = 0;
    Console.WriteLine($"Indexing {count:N0} graph nodes…");
    for (int i = 0; i < count; i++)
    {
        var node = graph.GetNode((NodeIndex)i, nodeStorage);
        if (!typeMap.TryGetValue(node.TypeIndex, out int typeId))
        {
            var type = graph.GetType(node.TypeIndex, typeStorage);
            typeId = types.Count; typeMap.Add(node.TypeIndex, typeId);
            types.Add(new(type.Name ?? "[unknown type]", Path.GetFileName(type.ModuleName ?? "")));
        }
        var children = new List<int>();
        for (var child = node.GetFirstChildIndex(); child != NodeIndex.Invalid; child = node.GetNextChildIndex())
        {
            if (++edges > HeapGraph.MaxEdges) throw new InvalidDataException("This release supports at most 20 million references.");
            children.Add((int)child);
        }
        var address = graph.GetAddress((NodeIndex)i);
        nodes[i] = new(typeId, node.Size, address, children.ToArray(), i == (int)graph.RootIndex || (address == 0 && node.Size == 0));
    }
    if (Hash() != hash) throw new IOException("The snapshot changed while being read. Copy it to a stable file and retry.");
    // Upstream sampling metadata can be absent. Preserve raw observations; never scale counts silently.
    bool sampled = dump.CountMultipliersByType != null || dump.AverageCountMultiplier > 1 || dump.AverageSizeMultiplier > 1;
    var result = new HeapGraph(types.ToArray(), nodes, (int)graph.RootIndex, info.Name, hash, sampled,
        sampled ? "Sampled source: counts and sizes describe captured nodes, not full-heap estimates." : "Counts and sizes describe the captured graph; capture completeness is not guaranteed.");
    GraphFile.Write(args[1], result);
    Console.WriteLine("Snapshot ready.");
    return 0;
}
catch (Exception ex) { Console.Error.WriteLine($"Could not import snapshot: {ex.Message}"); return 1; }
