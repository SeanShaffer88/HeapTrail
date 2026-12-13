using System.Runtime.CompilerServices;
namespace HeapTrail.Fixtures;
internal static class Program
{
    private static readonly CachedEntry[] Cache = Enumerable.Range(0, 4).Select(_ => new CachedEntry()).ToArray();
    private static readonly List<byte[]> LargeHeap = new();
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Add(int count) { for (int i = 0; i < count; i++) _ = new LeakedWindow(); }
    private static void Main()
    {
        Add(1); GC.KeepAlive(Cache); Console.WriteLine($"READY {Environment.ProcessId}");
        while (Console.ReadLine() is string command)
        {
            if (command == "grow") Add(24);
            else if (command == "fix") { EventHub.Clear(); Add(1); }
            // A real ~300 MB / ~300k-node heap for reader measurement; never counted on for exact totals.
            else if (command == "large") for (int i = 0; i < 300_000; i++) LargeHeap.Add(new byte[1024]);
            else if (command == "exit") break;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); GC.KeepAlive(Cache);
            Console.WriteLine("READY " + command);
        }
    }
}
internal sealed class CachedEntry { public readonly byte[] Data = new byte[1024]; }
internal static class EventHub
{
    public static event Action? Changed;
    public static void Register(Action action) => Changed += action;
    public static void Clear() => Changed = null;
    public static void Publish() => Changed?.Invoke();
}
internal sealed class LeakedWindow
{
    private readonly byte[] payload = new byte[32_768];
    public LeakedWindow() => EventHub.Register(OnChanged);
    private void OnChanged() => GC.KeepAlive(payload);
}
