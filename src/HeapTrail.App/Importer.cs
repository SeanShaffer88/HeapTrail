using System.Diagnostics;
using System.IO;
using HeapTrail.Core;

namespace HeapTrail.App;

internal static class Importer
{
    // STATUS_CONTROL_C_EXIT (0xC000013A): the reader shared our console and was interrupted by Ctrl+C.
    private const int ControlCExit = -1073741510;

    public static async Task<HeapGraph> Load(string path, IProgress<string> progress, CancellationToken token)
    {
        var temp = Path.Combine(Path.GetTempPath(), "HeapTrail", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var output = Path.Combine(temp, "snapshot.htgraph");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "HeapTrail.Worker.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(Path.GetFullPath(path)); start.ArgumentList.Add(output);
        try
        {
            using var process = Process.Start(start) ?? throw new IOException("Unable to start the snapshot reader.");
            using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
            var errors = process.StandardError.ReadToEndAsync();
            var logs = Task.Run(async () => { while (await process.StandardOutput.ReadLineAsync() is string line) progress.Report(line.Length > 500 ? line[..500] : line); });
            var exited = process.WaitForExitAsync();
            var watch = Stopwatch.StartNew();
            while (!exited.IsCompleted)
            {
                await Task.WhenAny(exited, Task.Delay(250));
                if (token.IsCancellationRequested)
                {
                    // Reap the reader before removing its temporary output.
                    if (!process.HasExited) process.Kill(true);
                    await exited; await logs; await errors;
                    token.ThrowIfCancellationRequested();
                }
                if (!process.HasExited)
                {
                    process.Refresh();
                    if (process.PrivateMemorySize64 > 2L * 1024 * 1024 * 1024 || watch.Elapsed > TimeSpan.FromMinutes(3))
                    {
                        process.Kill(true); await exited;
                        throw new IOException("Import exceeded this preview's 2 GiB worker / 3 minute limit. Try a smaller capture.");
                    }
                }
            }
            await exited; await logs; token.ThrowIfCancellationRequested();
            var error = await errors;
            // A reader stopped by console cancellation must report cancellation, not a malformed file.
            if (process.ExitCode == ControlCExit || token.IsCancellationRequested) throw new OperationCanceledException(token);
            if (process.ExitCode != 0) throw new InvalidDataException(string.IsNullOrWhiteSpace(error) ? $"Reader stopped (exit {process.ExitCode}). The snapshot may be malformed or too large." : error.Trim()[..Math.Min(error.Trim().Length, 1500)]);
            progress.Report("Preparing comparison and reference indexes…");
            return await Task.Run(() => GraphFile.Read(output, token), token);
        }
        finally
        {
            // This directory is created by this invocation and never taken from snapshot data.
            try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
