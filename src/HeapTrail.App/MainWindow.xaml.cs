using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HeapTrail.Core;
using Microsoft.Win32;

namespace HeapTrail.App;

public partial class MainWindow : Window
{
    private HeapGraph? before, after;
    private string? beforePath, afterPath;
    private ComparisonRow[] rows = [];
    private CancellationTokenSource? operation;
    private int? inspected;
    private readonly Stack<int> history = new();
    private bool dirty, initializing = true;
    private int selectionVersion;
    private sealed record NodeEntry(int Id, string Label);

    public MainWindow()
    {
        InitializeComponent(); initializing = false;
        SizeChanged += (_, _) => HeroPanel.Visibility = ActualHeight < 850 ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => { if (Environment.GetCommandLineArgs().Contains("--demo")) LoadDemo(); };
    }
    private void SetBusy(bool busy)
    {
        BaselineButton.IsEnabled = CurrentButton.IsEnabled = DemoButton.IsEnabled = OpenSessionButton.IsEnabled = !busy;
        TypesGrid.IsEnabled = InstancesList.IsEnabled = PathList.IsEnabled = IncomingList.IsEnabled = OutgoingList.IsEnabled = !busy;
        NotesBox.IsEnabled = !busy;
        SaveSessionButton.IsEnabled = ExportButton.IsEnabled = !busy && before != null && after != null;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
    private async Task Run(Func<CancellationToken, Task> work)
    {
        if (operation != null) return;
        operation = new(); var token = operation.Token; SetBusy(true);
        try { await work(token); }
        catch (OperationCanceledException) { StatusText.Text = "Canceled. Previously loaded snapshots are unchanged."; }
        catch (Exception ex) { StatusText.Text = "Operation failed. Previously loaded snapshots are unchanged."; MessageBox.Show(this, ex.Message, "HeapTrail", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { operation.Dispose(); operation = null; SetBusy(false); }
    }
    private IProgress<string> Progress() => new Progress<string>(s => StatusText.Text = s);
    private static string? ChooseSnapshot(Window owner)
    {
        var d = new OpenFileDialog { Title = "Open a .NET GC snapshot", Filter = "GC snapshots (*.gcdump)|*.gcdump", CheckFileExists = true };
        return d.ShowDialog(owner) == true ? d.FileName : null;
    }
    private async void LoadBefore_Click(object sender, RoutedEventArgs e) => await LoadSnapshot(true);
    private async void LoadAfter_Click(object sender, RoutedEventArgs e) => await LoadSnapshot(false);
    private async Task LoadSnapshot(bool baseline)
    {
        string? path = ChooseSnapshot(this); if (path == null) return;
        await Run(async token =>
        {
            var graph = await Importer.Load(path, Progress(), token);
            token.ThrowIfCancellationRequested();
            // A real capture must never be compared with an illustrative demo graph.
            if (baseline && after?.Fingerprint == "demonstration") { after = null; afterPath = null; }
            if (!baseline && before?.Fingerprint == "demonstration") { before = null; beforePath = null; }
            if (baseline) { before = graph; beforePath = path; } else { after = graph; afterPath = path; }
            dirty = true; Refresh();
        });
    }
    private void Refresh()
    {
        selectionVersion++; history.Clear(); inspected = null; ClearInspector();
        BaselineLabel.Text = before?.Label ?? "Before the repeated action"; CurrentLabel.Text = after?.Label ?? "After the repeated action";
        BeforeMetric.Text = before == null ? "—" : Format.Bytes(before.TotalBytes); AfterMetric.Text = after == null ? "—" : Format.Bytes(after.TotalBytes);
        BeforeCount.Text = before == null ? "No snapshot loaded" : $"{before.TotalObjects:N0} observed objects";
        AfterCount.Text = after == null ? "No snapshot loaded" : $"{after.TotalObjects:N0} observed objects";
        DeltaMetric.Text = before == null || after == null ? "—" : Format.SignedBytes(after.TotalBytes - before.TotalBytes);
        rows = before != null && after != null ? HeapGraph.Compare(before, after) : [];
        FilterRows();
        bool demo = before?.Fingerprint == "demonstration" || after?.Fingerprint == "demonstration";
        // A sampled capture describes only part of a heap; show the reader's own warning text.
        string? sampledWarning = before is { Sampled: true } ? before.Warning : after is { Sampled: true } ? after.Warning : null;
        CaptureNote.Text = demo ? "SYNTHETIC DEMO · An event hub keeps closed window view models reachable. These are illustrative graph fixtures, not captures from your computer." : (sampledWarning is null ? "" : sampledWarning + " ") + "Counts describe captured nodes. Type names + module file names are compared; object identities are not matched. Capture completeness is not guaranteed.";
        SaveSessionButton.IsEnabled = ExportButton.IsEnabled = before != null && after != null && operation == null;
        StatusText.Text = rows.Length > 0 ? $"Ready · {rows.Length:N0} types compared · original snapshots unchanged" : "Open both snapshots to compare, or use Explore a demo.";
    }
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (!initializing) FilterRows(); }
    private void FilterRows()
    {
        string query = SearchBox.Text.Trim();
        var visible = rows.Where(r => (GrowthOnly.IsChecked != true || r.ByteDelta > 0 || r.CountDelta > 0) && (r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Module.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        TypesGrid.ItemsSource = visible;
        RowsLabel.Text = $"{visible.Length:N0} / {rows.Length:N0} types · click column headers to sort";
    }
    private void ClearInspector()
    {
        InstancesList.ItemsSource = null; PathList.ItemsSource = null; IncomingList.ItemsSource = null; OutgoingList.ItemsSource = null;
        SelectedTypeLabel.Text = "Select a type to see instances in the current snapshot."; ObjectLabel.Text = "Each node ID belongs only to this snapshot."; BackButton.IsEnabled = false;
        PathNote.Text = "Select a current instance to follow one shortest observed path.";
    }
    private async void Type_Selected(object sender, SelectionChangedEventArgs e)
    {
        int version = ++selectionVersion; ClearInspector(); history.Clear(); inspected = null;
        if (TypesGrid.SelectedItem is not ComparisonRow row || after is not HeapGraph snapshot) return;
        SelectedTypeLabel.Text = $"{row.Type.Display}\n{row.AfterCount:N0} current objects · {row.AfterSize} shallow · {row.State}";
        var instances = await Task.Run(() => snapshot.Instances(row.Type).Take(200).ToArray());
        if (version != selectionVersion || snapshot != after) return;
        InstancesList.ItemsSource = instances.Select(i => Entry(snapshot, i)).ToArray();
        if (row.AfterCount > 200) SelectedTypeLabel.Text += "\nShowing first 200 instances in snapshot order.";
        if (instances.Length > 0) InstancesList.SelectedIndex = 0;
        else PathNote.Text = "This type has no current instances. Load the older capture as current to inspect its references.";
    }
    private static NodeEntry Entry(HeapGraph g, int id)
    {
        var n = g.Nodes[id]; string kind = n.Synthetic ? "root/group" : Format.Bytes(n.Size);
        return new(id, $"#{id:N0}  {g.Types[n.Type].Name}\n{kind} · {g.IncomingCount(id):N0} incoming");
    }
    private void Instance_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (InstancesList.SelectedItem is NodeEntry entry) { history.Clear(); Inspect(entry.Id, false); }
    }
    private void Inspect(int id, bool remember)
    {
        if (after == null) return;
        if (remember && inspected is int previous && previous != id) history.Push(previous);
        inspected = id; BackButton.IsEnabled = history.Count > 0;
        var node = after.Nodes[id]; ObjectLabel.Text = $"#{id:N0} · {Format.Bytes(node.Size)} shallow · {node.Children.Length:N0} outgoing";
        var path = after.PathFromRoot(id);
        PathList.ItemsSource = path.Take(500).Select(i => Entry(after, i)).ToArray();
        PathNote.Text = path.Length == 0 ? "No path to the root was found in this captured graph. This is not proof that the object is collectible." : $"One shortest observed path: {path.Length - 1:N0} edges. " + (path.Length > 500 ? "Showing the first 500 nodes. " : "") + "Double-click to inspect a node.";
        IncomingList.ItemsSource = after.Incoming(id).Distinct().Take(200).Select(i => Entry(after, i)).ToArray();
        IncomingNote.Text = $"{after.IncomingCount(id):N0} incoming edges. Showing up to 200 distinct referring nodes. Double-click to follow.";
        OutgoingList.ItemsSource = node.Children.Distinct().Take(200).Select(i => Entry(after, i)).ToArray();
    }
    private void Reference_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox list && list.SelectedItem is NodeEntry item) Inspect(item.Id, true);
    }
    private void Back_Click(object sender, RoutedEventArgs e) { if (history.TryPop(out int id)) Inspect(id, false); }
    private bool ConfirmReplace() => !dirty || MessageBox.Show(this, "Replace this investigation? Unsaved notes and snapshot choices will be lost.", "HeapTrail", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    private void Demo_Click(object sender, RoutedEventArgs e) { if (ConfirmReplace()) LoadDemo(); }
    private void LoadDemo()
    {
        (before, after) = Demo.Create(); beforePath = afterPath = null; NotesBox.Text = "Scenario: open and close a window repeatedly.\nHypothesis: the event hub still references the closed windows.\nNext: unsubscribe and compare a new capture."; dirty = true; Refresh();
        TypesGrid.SelectedItem = rows.First(r => r.Name == "Example.WindowViewModel");
    }
    private void Notes_Changed(object sender, TextChangedEventArgs e) { if (!initializing) dirty = true; }
    private void SaveSession_Click(object sender, RoutedEventArgs e)
    {
        if (before == null || after == null) return;
        var d = new SaveFileDialog { Filter = "HeapTrail investigation (*.htsession)|*.htsession", FileName = "Investigation.htsession" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            bool demo = before.Fingerprint == "demonstration" && after.Fingerprint == "demonstration";
            if (!demo && (beforePath == null || afterPath == null)) throw new InvalidOperationException("A mixed demo/file investigation cannot be saved. Load two files or use the complete demo.");
            string directory = Path.GetDirectoryName(d.FileName)!;
            var selected = TypesGrid.SelectedItem as ComparisonRow;
            var session = new Investigation(1, new(demo ? "" : Path.GetRelativePath(directory, beforePath!), before.Fingerprint), new(demo ? "" : Path.GetRelativePath(directory, afterPath!), after.Fingerprint), NotesBox.Text, selected?.Name, demo, selected?.Module);
            session.Write(d.FileName); dirty = false; StatusText.Text = "Investigation saved. Snapshot files stay in their original locations.";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not save", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private async void OpenSession_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "HeapTrail investigation (*.htsession)|*.htsession" };
        if (d.ShowDialog(this) != true || !ConfirmReplace()) return;
        await Run(async token =>
        {
            var session = Investigation.Read(d.FileName); HeapGraph b, a; string? bp = null, ap = null;
            if (session.Demo) (b, a) = Demo.Create();
            else
            {
                var directory = Path.GetDirectoryName(d.FileName)!;
                bp = Path.GetFullPath(session.Before.Path, directory); ap = Path.GetFullPath(session.After.Path, directory);
                b = await Importer.Load(bp, Progress(), token); a = await Importer.Load(ap, Progress(), token);
                if (!b.Fingerprint.Equals(session.Before.Sha256, StringComparison.OrdinalIgnoreCase) || !a.Fingerprint.Equals(session.After.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A referenced snapshot has changed. Open its current version manually to begin a new comparison.");
            }
            token.ThrowIfCancellationRequested();
            before = b; after = a; beforePath = bp; afterPath = ap; NotesBox.Text = session.Notes; dirty = false;
            SearchBox.Clear(); GrowthOnly.IsChecked = false; Refresh();
            TypesGrid.SelectedItem = rows.FirstOrDefault(r => r.Name == session.SelectedType && (session.SelectedModule == null || r.Module == session.SelectedModule));
        });
    }
    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (before == null || after == null) return;
        var dialog = new ExportWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var d = new SaveFileDialog { Filter = "HTML report (*.html)|*.html", FileName = "HeapTrail-report.html" };
        if (d.ShowDialog(this) != true) return;
        try { AtomicFile.Write(d.FileName, Report.Build(before, after, NotesBox.Text, inspected, dialog.Options)); StatusText.Text = "HTML report saved locally. No files were uploaded."; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Could not export", MessageBoxButton.OK, MessageBoxImage.Error); }
    }
    private void Help_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "Capture .gcdump files with Microsoft's dotnet-gcdump tool on a development/test process.\n\n1. Warm up the application and collect a baseline.\n2. Repeat the suspected action several times.\n3. Collect another snapshot and compare.\n4. Apply a fix and repeat under similar conditions.\n\nExample in your terminal:\ndotnet-gcdump collect -p <process-id> -o baseline.gcdump\n\nCollection triggers a full GC and can pause the target. HeapTrail itself only reads files; it does not attach to processes.\n\nPreview limits: 256 MiB file, 2 million nodes, 20 million references. Import is cancelable.\n\nA .gcdump records a graph, not allocation call stacks or complete object field values. Growth may be a cache, initialization, workload variation or a leak. See README for supported scope.", "Capture and interpretation", MessageBoxButton.OK, MessageBoxImage.Information);
    private void Cancel_Click(object sender, RoutedEventArgs e) => operation?.Cancel();
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (operation != null) { operation.Cancel(); e.Cancel = true; StatusText.Text = "Canceling import. Close again when it has stopped."; return; }
        if (dirty && MessageBox.Show(this, "Close without saving the current investigation?", "HeapTrail", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) e.Cancel = true;
    }
}
