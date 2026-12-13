using HeapTrail.Core;

int passed = 0, failed = 0;
void Test(string name, Action action) { try { action(); passed++; Console.WriteLine("PASS " + name); } catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e}"); } }
void Assert(bool condition, string why = "Assertion failed") { if (!condition) throw new Exception(why); }
void Throws<T>(Action a) where T : Exception { try { a(); } catch (T) { return; } throw new Exception("Expected " + typeof(T).Name); }
HeapGraph Graph(HeapNode[] nodes, HeapType[]? types = null) => new(types ?? [new("Root", ""), new("Thing", "App")], nodes, 0);
Test("Growth, fixed baseline and unchanged cache are distinguished", () =>
{
    var (b, a) = Demo.Create(); var delta = HeapGraph.Compare(b, a);
    Assert(delta.Single(x => x.Name == "Example.WindowViewModel").CountDelta == 24);
    Assert(delta.Single(x => x.Name == "Example.WindowViewModel").ByteDelta == 24 * 80);
    Assert(delta.Single(x => x.Name == "Example.BoundedCache").ByteDelta == 0);
    Assert(HeapGraph.Compare(b, b).All(x => x.ByteDelta == 0 && x.CountDelta == 0));
    Assert(HeapGraph.Compare(a, b).Single(x => x.Name == "Example.WindowViewModel").CountDelta == -24);
});
Test("Cycles terminate and shortest path wins", () =>
{
    var g = Graph([new(0,0,0,[1,3],true),new(1,8,1,[2]),new(1,8,2,[1,4]),new(1,8,3,[4]),new(1,8,4,[])]);
    Assert(g.PathFromRoot(4).SequenceEqual([0,3,4])); Assert(g.Incoming(4).Order().SequenceEqual([2,3]));
});
Test("Unreachable cycles do not become roots", () =>
{
    var g = Graph([new(0,0,0,[],true),new(1,8,1,[2]),new(1,8,2,[1])]); Assert(g.PathFromRoot(1).Length == 0);
});
Test("Root back-edge terminates and root path is identity", () =>
{
    var g = Graph([new(0,0,0,[1],true),new(1,8,1,[0])]); Assert(g.PathFromRoot(1).SequenceEqual([0,1])); Assert(g.PathFromRoot(0).SequenceEqual([0]));
});
Test("Long paths are not silently truncated by the engine", () =>
{
    var nodes = Enumerable.Range(0, 1200).Select(i => new HeapNode(i == 0 ? 0 : 1, i == 0 ? 0 : 8, (ulong)i, i == 1199 ? [] : [i+1], i == 0)).ToArray(); Assert(Graph(nodes).PathFromRoot(1199).Length == 1200);
});
Test("Equal type names in separate modules do not collapse", () =>
{
    var g = Graph([new(0,0,0,[1,2],true),new(1,8,1,[]),new(2,16,2,[])], [new("Root",""),new("Thing","A"),new("Thing","B")]); Assert(g.Statistics.Count == 2); Assert(g.TotalBytes == 24);
});
Test("Types absent on either side appear with signed deltas", () =>
{
    var b = Graph([new(0,0,0,[1],true),new(1,8,1,[])]); var a = Graph([new(0,0,0,[],true)]); var r = HeapGraph.Compare(b,a).Single(); Assert(r.CountDelta == -1 && r.State == "Absent now"); Assert(HeapGraph.Compare(a,b).Single().State == "New type");
});
Test("Synthetic groups are excluded from type statistics", () =>
{
    var g = Graph([new(0,0,0,[1],true),new(0,0,0,[2],true),new(1,32,1,[])]); Assert(g.TotalObjects == 1 && g.TotalBytes == 32 && g.PathFromRoot(2).Length == 3);
});
Test("Bad references and negative sizes rejected", () =>
{
    Throws<InvalidDataException>(() => Graph([new(0,0,0,[7],true)])); Throws<InvalidDataException>(() => Graph([new(0,-1,0,[],true)]));
});
Test("Cancellation honored during graph construction", () =>
{
    Throws<OperationCanceledException>(() => new HeapGraph([new("A","")], [new(0,0,0,[],true)], 0, cancellation: new CancellationToken(true)));
});
Test("Worker transport round-trips graph and rejects truncation", () =>
{
    var file = Path.GetTempFileName(); try { var g = Demo.Create().After; GraphFile.Write(file,g); var r = GraphFile.Read(file); Assert(r.TotalBytes == g.TotalBytes && r.PathFromRoot(5).SequenceEqual(g.PathFromRoot(5))); File.WriteAllBytes(file, File.ReadAllBytes(file)[..30]); Throws<EndOfStreamException>(() => GraphFile.Read(file)); } finally { File.Delete(file); }
});
Test("HTML escapes untrusted names and notes; privacy choices enforced", () =>
{
    var g = Graph([new(0,0,0,[1],true),new(1,8,1,[])], [new("Root",""),new("<script>alert(1)</script>","private")]);
    string html = Report.Build(g,g,"<img src=x>",1,new(true,true,true)); Assert(!html.Contains("<script>") && html.Contains("&lt;script&gt;") && !html.Contains("<img src=x>"));
    html = Report.Build(g,g,"SECRET",1,new(false,false,false)); Assert(!html.Contains("SECRET") && !html.Contains("alert(1)"));
});
Test("Investigation version and required references checked", () =>
{
    var file = Path.GetTempFileName(); try { new Investigation(1,new("", "demonstration"),new("", "demonstration"),"Notes",null,true).Write(file); Assert(Investigation.Read(file).Notes == "Notes"); File.WriteAllText(file,"{\"Version\":2}"); Throws<InvalidDataException>(() => Investigation.Read(file)); } finally { File.Delete(file); }
});
Test("Shared child shows alternate retainers without claiming exclusivity", () =>
{
    var g = Graph([new(0,0,0,[1,2],true),new(1,8,1,[3]),new(1,8,2,[3]),new(1,64,3,[])]); Assert(g.IncomingCount(3) == 2); Assert(g.PathFromRoot(3).Length == 3); Assert(g.TotalBytes == 80);
});
Test("Sampled graphs keep their partial-heap warning through transport and reports", () =>
{
    const string warning = "Sampled source: counts and sizes describe captured nodes, not full-heap estimates.";
    var g = new HeapGraph([new("Root",""),new("Thing","App")], [new(0,0,0,[1],true),new(1,8,1,[])], 0, "capture", "abc", sampled: true, warning: warning);
    var file = Path.GetTempFileName();
    try
    {
        GraphFile.Write(file, g); var round = GraphFile.Read(file);
        Assert(round.Sampled && round.Warning == warning, "Sampled flag or warning lost in transport");
        var html = Report.Build(round, round, "", null, new(true, true, false));
        Assert(html.Contains("Sampled input") && html.Contains("not full-heap estimates"), "Report must say results describe only part of a heap");
    }
    finally { File.Delete(file); }
});
Test("Large synthetic graph indexes within preview memory bounds", () =>
{
    const int n = 200_000;
    var nodes = new HeapNode[n];
    for (int i = 0; i < n; i++) nodes[i] = new(i == 0 ? 0 : 1, 8, (ulong)i, i == n - 1 ? [] : [i + 1], i == 0);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var g = Graph(nodes);
    Assert(g.PathFromRoot(n - 1).Length == n, "Long path must survive indexing");
    Assert(g.IncomingCount(n - 1) == 1, "Incoming index must survive at scale");
    long managed = GC.GetTotalMemory(true);
    GC.KeepAlive(g); // Keep the measured graph alive until after the collection above.
    Console.WriteLine($"MEASURE large-graph nodes={n:N0} elapsed_s={watch.Elapsed.TotalSeconds:F1} managed_MiB={managed / (1024 * 1024)}");
    Assert(managed < 512L * 1024 * 1024, $"Managed memory {managed:N0} bytes exceeded the 512 MiB expectation for {n:N0} nodes");
});
if (args.Length == 3)
{
    Test("Real captures: leaked windows grow then return to baseline", () =>
    {
        var b = GraphFile.Read(args[0]); var a = GraphFile.Read(args[1]); var f = GraphFile.Read(args[2]);
        long Count(HeapGraph g) => g.Statistics.Single(x => x.Type.Name == "HeapTrail.Fixtures.LeakedWindow").Count;
        Assert(Count(b) == 1 && Count(a) == 25 && Count(f) == 1, $"Counts: {Count(b)}, {Count(a)}, {Count(f)}");
        long CacheCount(HeapGraph g) => g.Statistics.Single(x => x.Type.Name == "HeapTrail.Fixtures.CachedEntry").Count;
        Assert(CacheCount(b) == 4 && CacheCount(a) == 4 && CacheCount(f) == 4, "Bounded cache must stay constant");
        int instance = a.Instances(a.Statistics.Single(x => x.Type.Name == "HeapTrail.Fixtures.LeakedWindow").Type).First(); Assert(a.PathFromRoot(instance).Length > 1); Assert(a.IncomingCount(instance) > 0);
        var c = HeapGraph.Compare(b,a).Single(x => x.Name == "HeapTrail.Fixtures.LeakedWindow"); Assert(c.CountDelta == 24);
        Assert(HeapGraph.Compare(a,f).Single(x => x.Name == "HeapTrail.Fixtures.LeakedWindow").CountDelta == -24);
        Assert(a.PathFromRoot(instance).Any(i => a.Types[a.Nodes[i].Type].Name.Contains("System.Action")), "Event delegate is present on retaining path");
    });
}
Console.WriteLine($"{passed} passed, {failed} failed"); return failed == 0 ? 0 : 1;
