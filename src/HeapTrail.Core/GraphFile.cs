using System.Text;

namespace HeapTrail.Core;

/// <summary>Private, versioned worker transport. Never executes snapshot content.</summary>
public static class GraphFile
{
    private const string Magic = "HeapTrail.Graph.1";
    public static void Write(string path, HeapGraph graph)
    {
        using var stream = File.Create(path); using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Magic); writer.Write(graph.Label); writer.Write(graph.Fingerprint); writer.Write(graph.Sampled); writer.Write(graph.Warning);
        writer.Write(graph.Types.Length); writer.Write(graph.Nodes.Length); writer.Write(graph.Root);
        foreach (var type in graph.Types) { writer.Write(type.Name); writer.Write(type.Module); }
        foreach (var node in graph.Nodes)
        {
            writer.Write(node.Type); writer.Write(node.Size); writer.Write(node.Address); writer.Write(node.Synthetic); writer.Write(node.Children.Length);
            foreach (int child in node.Children) writer.Write(child);
        }
    }
    public static HeapGraph Read(string path, CancellationToken token = default)
    {
        using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream, Encoding.UTF8);
        if (reader.ReadString() != Magic) throw new InvalidDataException("Unsupported HeapTrail graph format.");
        var label = reader.ReadString(); var fingerprint = reader.ReadString(); var sampled = reader.ReadBoolean(); var warning = reader.ReadString();
        int typeCount = reader.ReadInt32(), count = reader.ReadInt32(), root = reader.ReadInt32();
        if (typeCount is < 1 or > HeapGraph.MaxNodes || count is < 1 or > HeapGraph.MaxNodes) throw new InvalidDataException("Graph limits exceeded.");
        var types = new HeapType[typeCount];
        for (int i = 0; i < typeCount; i++) { token.ThrowIfCancellationRequested(); types[i] = new(reader.ReadString(), reader.ReadString()); }
        var nodes = new HeapNode[count]; long edges = 0;
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int type = reader.ReadInt32(); long size = reader.ReadInt64(); ulong address = reader.ReadUInt64(); bool synthetic = reader.ReadBoolean(); int children = reader.ReadInt32();
            edges += children;
            if (children < 0 || edges > HeapGraph.MaxEdges || (long)children * 4 > stream.Length - stream.Position) throw new InvalidDataException("Invalid reference count.");
            var refs = new int[children]; for (int c = 0; c < children; c++) refs[c] = reader.ReadInt32();
            nodes[i] = new(type, size, address, refs, synthetic);
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected trailing graph data.");
        return new(types, nodes, root, label, fingerprint, sampled, warning, token);
    }
}
