namespace HeapTrail.Core;

public static class Demo
{
    public static (HeapGraph Before, HeapGraph After) Create()
    {
        HeapType[] types = [new("[GC roots]", ""), new("Example.EventHub", "Demo"), new("Example.WindowViewModel", "Demo"), new("System.Byte[]", "System.Private.CoreLib"), new("Example.BoundedCache", "Demo")];
        HeapGraph Make(int windows, string label)
        {
            var nodes = new List<HeapNode> { new(0, 0, 0, [1, 2], true), new(1, 48, 0x1000, Enumerable.Range(0, windows).Select(i => 3 + i * 2).ToArray()), new(4, 256, 0x1100, []) };
            for (int i = 0; i < windows; i++) { int index = nodes.Count; nodes.Add(new(2, 80, (ulong)(0x2000 + i * 0x100), [index + 1])); nodes.Add(new(3, 32_792, (ulong)(0x2080 + i * 0x100), [])); }
            return new(types, nodes.ToArray(), 0, label, "demonstration", warning: "Synthetic demonstration. These are not snapshots of a running process.");
        }
        return (Make(1, "Demo · baseline"), Make(25, "Demo · after repeated window opens"));
    }
}
