using System.Text.Json;
using HeapTrail.App;
using HeapTrail.Core;

const string Usage = "Usage: HeapTrail.Cli compare BEFORE.gcdump AFTER.gcdump [--limit N] [--filter TEXT] | HeapTrail.Cli demo [--limit N] [--filter TEXT]\n       HeapTrail.Cli instances FILE.gcdump --filter TEXT [--limit N]\n       HeapTrail.Cli references FILE.gcdump --node N [--limit N]";
if (args is [] or ["--help"] or ["-h"])
{
    Console.WriteLine(Usage);
    return 0;
}
if (args is ["--version"])
{
    Console.WriteLine(typeof(HeapGraph).Assembly.GetName().Version);
    return 0;
}

bool demo = args[0] == "demo";
bool inspect = args[0] is "instances" or "references";
bool reference = args[0] == "references";
if (inspect && (args.Length < 2 || args[1].StartsWith("--")))
    return UsageError("Provide one capture path.");
if (!demo && !inspect && (args[0] != "compare" || args.Length < 3 || args[1].StartsWith("--") || args[2].StartsWith("--")))
    return UsageError("Expected demo or compare with two snapshot paths.");
int limit = 100;
string? filter = null;
int? node = null;
var seen = new HashSet<string>(StringComparer.Ordinal);
for (int i = demo ? 1 : inspect ? 2 : 3; i < args.Length; i += 2)
{
    string option = args[i];
    if (i + 1 >= args.Length || !seen.Add(option)) return UsageError($"Missing or repeated option: {option}");
    switch (option)
    {
        case "--limit" when int.TryParse(args[i + 1], out int n) && n is >= 1 and <= 5000: limit = n; break;
        case "--node" when reference && int.TryParse(args[i + 1], out int id) && id >= 0: node = id; break;
        case "--filter" when !reference && args[i + 1].Length > 0 && !args[i + 1].StartsWith("--"): filter = args[i + 1]; break;
        default: return UsageError($"Unknown option or invalid value: {option}");
    }
}

if (reference && node is null) return UsageError("references requires --node N.");
if (inspect && !reference && filter is null) return UsageError("instances requires --filter TEXT.");

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += Cancel;
// Deterministic cancellation for scripts/integration.py; no effect unless the variable is set.
if (Environment.GetEnvironmentVariable("HEAPTRAIL_TEST_CANCEL") == "1") cancel.Cancel();
try
{
    var progress = new StderrProgress();
    if (inspect)
    {
        var graph = await Importer.Load(args[1], progress, cancel.Token);
        if (reference)
        {
            if (node is not int id || id >= graph.Nodes.Length) return UsageError("--node is outside this snapshot.");
            var target = graph.Nodes[id];
            var path = graph.PathFromRoot(id);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schema_version = 1, sampled = graph.Sampled, warning = graph.Warning, node = Describe(graph, id),
                incoming_count = graph.IncomingCount(id), outgoing_count = target.Children.Length,
                incoming = graph.Incoming(id).Take(limit).Select(i => Describe(graph, i)),
                outgoing = target.Children.Take(limit).Select(i => Describe(graph, i)),
                path_length = path.Length, path = path.Take(limit).Select(i => Describe(graph, i))
            }));
        }
        else
        {
            if (filter is null) return UsageError("instances requires --filter TEXT.");
            var ids = Enumerable.Range(0, graph.Nodes.Length).Where(i => !graph.Nodes[i].Synthetic &&
                (graph.Types[graph.Nodes[i].Type].Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || graph.Types[graph.Nodes[i].Type].Module.Contains(filter, StringComparison.OrdinalIgnoreCase)));
            var page = ids.Take(limit + 1).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                schema_version = 1, sampled = graph.Sampled, warning = graph.Warning, truncated = page.Length > limit,
                rows = page.Take(limit).Select(i => Describe(graph, i))
            }));
        }
        return 0;
    }
    var (before, after) = demo ? Demo.Create() : (await Importer.Load(args[1], progress, cancel.Token), await Importer.Load(args[2], progress, cancel.Token));
    var rows = HeapGraph.Compare(before, after)
        .Where(row => filter is null || row.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || row.Module.Contains(filter, StringComparison.OrdinalIgnoreCase))
        .ToArray();
    var output = new
    {
        schema_version = 1, synthetic = demo, sampled = before.Sampled || after.Sampled,
        warnings = Warnings(before, after), matching_types = rows.Length,
        truncated = rows.Length > limit,
        before = Summary(before), after = Summary(after),
        rows = rows.Take(limit).Select(row => new
        {
            type = row.Name, module = row.Module, before_objects = row.BeforeCount, after_objects = row.AfterCount,
            before_shallow_bytes = row.BeforeBytes, after_shallow_bytes = row.AfterBytes,
            object_delta = row.CountDelta, shallow_byte_delta = row.ByteDelta
        })
    };
    Console.WriteLine(JsonSerializer.Serialize(output));
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Comparison canceled.");
    return 130;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or OverflowException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
finally { Console.CancelKeyPress -= Cancel; }

void Cancel(object? _, ConsoleCancelEventArgs e) { e.Cancel = true; cancel.Cancel(); }
static object Describe(HeapGraph graph, int id)
{
    var node = graph.Nodes[id];
    var type = graph.Types[node.Type];
    return new { id, type = type.Name, module = type.Module, shallow_bytes = node.Size, synthetic = node.Synthetic };
}
static object Summary(HeapGraph graph) => new { objects = graph.TotalObjects, shallow_bytes = graph.TotalBytes, sampled = graph.Sampled };
static string[] Warnings(HeapGraph before, HeapGraph after) =>
    new[] { before.Warning, after.Warning }.Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.Ordinal).ToArray();
static int UsageError(string message) { Console.Error.WriteLine(message); Console.Error.WriteLine("Run HeapTrail.Cli --help for usage."); return 2; }
file sealed class StderrProgress : IProgress<string>
{
    public void Report(string value) => Console.Error.WriteLine(value);
}
