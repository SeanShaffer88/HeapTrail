using HeapTrail.App;

if (args.Length != 2) { Console.Error.WriteLine("Usage: ImportTests valid.gcdump malformed.gcdump"); return 2; }
int passed = 0;
var progress = new Progress<string>();
var graph = await Importer.Load(args[0], progress, CancellationToken.None);
if (graph.Statistics.Single(s => s.Type.Name == "HeapTrail.Fixtures.LeakedWindow").Count != 25) throw new Exception("Desktop importer produced incorrect data");
Console.WriteLine("PASS supervised desktop import"); passed++;
try { await Importer.Load(args[1], progress, CancellationToken.None); throw new Exception("Malformed import accepted"); }
catch (InvalidDataException) { Console.WriteLine("PASS supervised reader failure"); passed++; }
var tempRoot = Path.Combine(Path.GetTempPath(), "HeapTrail");
var existing = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).ToHashSet() : [];
try { await Importer.Load(args[0], progress, new CancellationToken(true)); throw new Exception("Canceled import accepted"); }
catch (OperationCanceledException) { Console.WriteLine("PASS supervised import cancellation"); passed++; }
if (Directory.Exists(tempRoot) && Directory.GetDirectories(tempRoot).Any(d => !existing.Contains(d))) throw new Exception("Canceled import left a temporary directory");
Console.WriteLine("PASS canceled import cleanup"); passed++;
Console.WriteLine($"{passed} importer checks passed"); return 0;
