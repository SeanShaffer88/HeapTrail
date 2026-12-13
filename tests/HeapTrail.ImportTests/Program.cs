using HeapTrail.App;
using HeapTrail.Core;

if (args.Length != 4) { Console.Error.WriteLine("Usage: ImportTests baseline.gcdump growth.gcdump fixed.gcdump malformed.gcdump"); return 2; }
int passed = 0;
var progress = new Progress<string>();
void ExpectCount(HeapGraph graph, string type, long count)
{
    var actual = graph.Statistics.Single(s => s.Type.Name == type).Count;
    if (actual != count) throw new Exception($"{type}: expected {count}, imported {actual}");
}
// The desktop importer runs over the same known leak and fixed captures as the command line.
var baseline = await Importer.Load(args[0], progress, CancellationToken.None);
ExpectCount(baseline, "HeapTrail.Fixtures.LeakedWindow", 1);
ExpectCount(baseline, "HeapTrail.Fixtures.CachedEntry", 4);
Console.WriteLine("PASS desktop import of baseline capture"); passed++;
var growth = await Importer.Load(args[1], progress, CancellationToken.None);
ExpectCount(growth, "HeapTrail.Fixtures.LeakedWindow", 25);
ExpectCount(growth, "HeapTrail.Fixtures.CachedEntry", 4);
Console.WriteLine("PASS desktop import of growth capture"); passed++;
var fixedCapture = await Importer.Load(args[2], progress, CancellationToken.None);
ExpectCount(fixedCapture, "HeapTrail.Fixtures.LeakedWindow", 1);
ExpectCount(fixedCapture, "HeapTrail.Fixtures.CachedEntry", 4);
Console.WriteLine("PASS desktop import of fixed capture"); passed++;
try { await Importer.Load(args[3], progress, CancellationToken.None); throw new Exception("Malformed import accepted"); }
catch (InvalidDataException error)
{
    const string prefix = "Could not import snapshot";
    if (!error.Message.Contains(prefix, StringComparison.Ordinal) || error.Message.Length <= prefix.Length)
        throw new Exception($"Malformed import failed without a clear message: {error.Message}");
    Console.WriteLine("PASS supervised reader failure reports a clear message"); passed++;
}
var tempRoot = Path.Combine(Path.GetTempPath(), "HeapTrail");
var existing = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).ToHashSet() : [];
try { await Importer.Load(args[1], progress, new CancellationToken(true)); throw new Exception("Canceled import accepted"); }
catch (OperationCanceledException) { Console.WriteLine("PASS supervised import cancellation"); passed++; }
if (Directory.Exists(tempRoot) && Directory.GetDirectories(tempRoot).Any(d => !existing.Contains(d))) throw new Exception("Canceled import left a temporary directory");
Console.WriteLine("PASS canceled import cleanup"); passed++;
Console.WriteLine($"{passed} importer checks passed"); return 0;
