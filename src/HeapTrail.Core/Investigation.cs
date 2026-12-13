using System.Net;
using System.Text;
using System.Text.Json;

namespace HeapTrail.Core;

public sealed record SnapshotReference(string Path, string Sha256);
public sealed record Investigation(int Version, SnapshotReference Before, SnapshotReference After, string Notes, string? SelectedType, bool Demo = false, string? SelectedModule = null)
{
    public static Investigation Read(string path)
    {
        if (new FileInfo(path).Length > 1_048_576) throw new InvalidDataException("Investigation file exceeds 1 MiB.");
        var value = JsonSerializer.Deserialize<Investigation>(File.ReadAllText(path)) ?? throw new InvalidDataException("Empty investigation.");
        if (value.Version != 1 || value.Before is null || value.After is null || value.Notes is null || value.Notes.Length > 100_000)
            throw new InvalidDataException("Unsupported or invalid investigation.");
        if (!value.Demo && (!Valid(value.Before) || !Valid(value.After))) throw new InvalidDataException("Invalid snapshot reference.");
        return value;
    }
    private static bool Valid(SnapshotReference s) => !string.IsNullOrWhiteSpace(s.Path) && s.Sha256?.Length == 64 && s.Sha256.All(Uri.IsHexDigit);
    public void Write(string path) => AtomicFile.Write(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var temp = Path.GetFullPath(path) + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, text, new UTF8Encoding(false)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
public sealed record ReportOptions(bool IncludeTypeNames, bool IncludeNotes, bool IncludeRetentionPath);
public static class Report
{
    public static string Build(HeapGraph before, HeapGraph after, string notes, int? selectedNode, ReportOptions options)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var b = new StringBuilder("<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>HeapTrail investigation</title><style>body{font:16px system-ui;max-width:1100px;margin:48px auto;padding:0 24px;color:#17212e;background:#f7f9fc}h1{letter-spacing:-1px}table{border-collapse:collapse;width:100%;background:white}td,th{padding:12px;text-align:left;border-bottom:1px solid #dfe5ed;overflow-wrap:anywhere}aside{background:#e5f3ef;padding:20px;border-radius:12px}pre{white-space:pre-wrap;overflow-wrap:anywhere}li{margin:8px}</style><h1>HeapTrail for .NET</h1><p>Local snapshot comparison · ");
        b.Append(DateTimeOffset.UtcNow.ToString("u")).Append("</p><aside>Growth is an observation, not proof of a leak. Counts and shallow bytes describe the captured graph. Node identities are not matched across snapshots.</aside>");
        if (before.Fingerprint == "demonstration" || after.Fingerprint == "demonstration") b.Append("<p><strong>Synthetic demonstration — not a live process capture.</strong></p>");
        if (before.Sampled || after.Sampled)
        {
            b.Append("<p><strong>Sampled input: observed counts are not full-heap estimates.</strong>");
            string warning = before.Sampled ? before.Warning : after.Warning;
            if (!string.IsNullOrWhiteSpace(warning)) b.Append(' ').Append(E(warning));
            b.Append("</p>");
        }
        b.Append($"<h2>Overview</h2><p>Baseline: {before.TotalObjects:N0} objects / {E(Format.Bytes(before.TotalBytes))}<br>Current: {after.TotalObjects:N0} objects / {E(Format.Bytes(after.TotalBytes))}<br>Change: {E(Format.SignedBytes(after.TotalBytes - before.TotalBytes))}</p>");
        b.Append("<p>Snapshot file paths and file names, object addresses and field values are not added. Included names or notes may contain private details. Capture completeness is not guaranteed.</p>");
        if (options.IncludeTypeNames)
        {
            var rows = HeapGraph.Compare(before, after);
            b.Append("<h2>Types · ordered by byte growth</h2><p>At most 5,000 rows. Type and module names may identify application internals.</p><table><tr><th>Type / module</th><th>Baseline count</th><th>Current count</th><th>Count Δ</th><th>Shallow bytes Δ</th></tr>");
            foreach (var r in rows.Take(5000)) b.Append($"<tr><td>{E(r.Type.Display)}</td><td>{r.BeforeCount:N0}</td><td>{r.AfterCount:N0}</td><td>{r.CountDelta:+0;-0;0}</td><td>{r.ByteDelta:+0;-0;0}</td></tr>");
            b.Append("</table>");
        }
        if (options.IncludeRetentionPath && selectedNode is int node)
        {
            b.Append("<h2>One shortest observed path in the current snapshot</h2><p>A path explains reachability. It is not an exclusive-retention or retained-size calculation. Edge field names and weak-reference strength are unavailable here.</p>");
            var path = after.PathFromRoot(node);
            if (path.Length == 0) b.Append("<p>No path found in the captured graph.</p>");
            else { b.Append("<ol>"); foreach (var n in path.Take(500)) b.Append($"<li>{E(after.Types[after.Nodes[n].Type].Display)}</li>"); b.Append("</ol>"); if (path.Length > 500) b.Append("<p>Path truncated after 500 nodes.</p>"); }
        }
        if (options.IncludeNotes) b.Append($"<h2>Investigation notes</h2><pre>{E(notes)}</pre>");
        return b.Append("<p>Generated by HeapTrail. No external resources or scripts.</p></html>").ToString();
    }
}
