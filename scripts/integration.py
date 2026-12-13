"""Capture only HeapTrail's own fixture and verify growth/fix. Requires dotnet-gcdump."""
import argparse
import json
import os
import pathlib
import re
import signal
import subprocess
import sys
import threading
import time
import traceback


def report_exception(exc_type, exc, tb):
    """Print full detail locally and as a GitHub annotation when running in Actions."""
    text = ''.join(traceback.format_exception(exc_type, exc, tb))
    for attribute in ('stdout', 'stderr'):
        detail = getattr(exc, attribute, None)
        if detail:
            text += f'{attribute} (tail):\n{str(detail)[-1200:]}\n'
    print(text, flush=True)
    if os.environ.get('GITHUB_ACTIONS'):
        # Lead with the location and a bounded message so huge assert payloads cannot bury the cause.
        frames = traceback.format_tb(tb)
        location = frames[-1] if frames else ''
        detail = ''
        for attribute in ('stderr', 'stdout'):
            value = getattr(exc, attribute, None)
            if value:
                detail += f'\n{attribute} tail: {str(value)[-400:]}'
        summary = f'{exc_type.__name__}: {str(exc)[:500]}{detail}\nfailed at:\n{location}'
        escaped = summary.replace('%', '%25').replace('\r', '%0D').replace('\n', '%0A')
        print(f'::error title=integration.py failed::{escaped}', flush=True)


sys.excepthook = report_exception


def note(line):
    """Record a validation result in the log and, on Actions, as an annotation."""
    print(line, flush=True)
    if os.environ.get('GITHUB_ACTIONS'):
        print(f'::notice title=HeapTrail validation::{line}', flush=True)


p = argparse.ArgumentParser()
p.add_argument('--dotnet', default='dotnet')
p.add_argument('--gcdump', default='dotnet-gcdump')
p.add_argument('--output', default='artifacts/integration')
p.add_argument('--require-legacy', action='store_true', help='fail instead of skipping when no .NET 8 runtime is installed')
a = p.parse_args()
root = pathlib.Path(__file__).resolve().parents[1]
out = (root / a.output).resolve()
out.mkdir(parents=True, exist_ok=True)
flags = subprocess.CREATE_NO_WINDOW if hasattr(subprocess, 'CREATE_NO_WINDOW') else 0
def run(args):
    result = subprocess.run([str(x) for x in args], cwd=root, capture_output=True, text=True, timeout=300, creationflags=flags)
    print(result.stdout, end='')
    if result.stderr: print(result.stderr, end='')
    if os.environ.get('GITHUB_ACTIONS'):
        for line in result.stdout.splitlines():
            if line.startswith(('PASS desktop', 'PASS supervised', 'PASS canceled import', 'MEASURE')):
                print(f'::notice title=HeapTrail validation::{line}', flush=True)
    result.check_returncode()

def peak_private_mib(pid):
    """Peak private commit of a Windows process in MiB (high-water mark), or None."""
    if os.name != 'nt': return None
    import ctypes
    from ctypes import wintypes
    class Counters(ctypes.Structure):
        _fields_ = [
            ('cb', wintypes.DWORD), ('PageFaultCount', wintypes.DWORD),
            ('PeakWorkingSetSize', ctypes.c_size_t), ('WorkingSetSize', ctypes.c_size_t),
            ('QuotaPeakPagedPoolUsage', ctypes.c_size_t), ('QuotaPagedPoolUsage', ctypes.c_size_t),
            ('QuotaPeakNonPagedPoolUsage', ctypes.c_size_t), ('QuotaNonPagedPoolUsage', ctypes.c_size_t),
            ('PagefileUsage', ctypes.c_size_t), ('PeakPagefileUsage', ctypes.c_size_t),
        ]
    kernel32, psapi = ctypes.windll.kernel32, ctypes.windll.psapi
    kernel32.OpenProcess.restype = wintypes.HANDLE
    kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    psapi.GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(Counters), wintypes.DWORD]
    psapi.GetProcessMemoryInfo.restype = wintypes.BOOL
    handle = kernel32.OpenProcess(0x0400 | 0x0010, False, pid)  # QUERY_INFORMATION | VM_READ
    if not handle: return None
    try:
        counters = Counters(); counters.cb = ctypes.sizeof(Counters)
        if not psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb): return None
        return counters.PeakPagefileUsage / (1024 * 1024)
    finally:
        kernel32.CloseHandle(handle)

def run_measured(args, label):
    """Run the reader directly and report elapsed time and peak private memory."""
    args = [str(x) for x in args]
    started = time.time()
    process = subprocess.Popen(args, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, creationflags=flags)
    peak = None
    while process.poll() is None:
        try:
            sample = peak_private_mib(process.pid)
        except Exception:
            sample = None  # Measurement must never break the import itself.
        if sample is not None: peak = sample
        time.sleep(0.1)
    stdout, stderr = process.communicate()
    print(stdout, end='')
    if stderr: print(stderr, end='')
    if process.returncode != 0: raise subprocess.CalledProcessError(process.returncode, args, stdout, stderr)
    graph = pathlib.Path(args[-1])
    graph_bytes = graph.stat().st_size if graph.exists() else 0
    note(f"MEASURE worker {label}: elapsed_s={time.time() - started:.1f} peak_private_mib={peak if peak is not None else 'unknown'} graph_bytes={graph_bytes}")

for project in ['tests/HeapTrail.Fixtures', 'tests/HeapTrail.Fixtures.Net8', 'src/HeapTrail.Worker', 'tests/HeapTrail.Tests', 'tests/HeapTrail.ImportTests', 'src/HeapTrail.Cli']:
    run([a.dotnet, 'build', project, '-c', 'Release', '-m:1'])
fixture = root / 'tests/HeapTrail.Fixtures/bin/Release/net10.0/HeapTrail.Fixtures.dll'
legacy_fixture = root / 'tests/HeapTrail.Fixtures.Net8/bin/Release/net8.0/HeapTrail.Fixtures.Net8.dll'
worker = root / 'src/HeapTrail.Worker/bin/Release/net10.0/HeapTrail.Worker.dll'
runtimes = subprocess.run([a.dotnet, '--list-runtimes'], capture_output=True, text=True, check=True, creationflags=flags).stdout
legacy_ready = re.search(r'(?m)^Microsoft\.NETCore\.App 8\.', runtimes) is not None
if not legacy_ready and a.require_legacy:
    raise RuntimeError('No .NET 8 runtime installed but --require-legacy was given')
proc = subprocess.Popen([a.dotnet, str(fixture)], cwd=root, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, creationflags=flags)
try:
    assert proc.stdout.readline().startswith('READY ')
    graphs = []
    for name, command in [('baseline', None), ('growth', 'grow'), ('fixed', 'fix')]:
        if command:
            proc.stdin.write(command + '\n'); proc.stdin.flush()
            assert proc.stdout.readline().startswith('READY ')
        capture = out / (name + '.gcdump')
        run([a.gcdump, 'collect', '-p', proc.pid, '-o', capture, '-t', '60'])
        report = subprocess.run([a.gcdump, 'report', str(capture)], capture_output=True, text=True, check=True, timeout=60, creationflags=flags).stdout
        expected = 25 if name == 'growth' else 1
        assert re.search(r'(?m)^\s+24\s+' + str(expected) + r'\s+HeapTrail\.Fixtures\.LeakedWindow\s', report), report
        assert re.search(r'(?m)^\s+24\s+4\s+HeapTrail\.Fixtures\.CachedEntry\s', report), report
        graph = out / (name + '.htgraph')
        run_measured([a.dotnet, str(worker), capture, graph], name)
        graphs.append(graph)
    tests = root / 'tests/HeapTrail.Tests/bin/Release/net10.0/HeapTrail.Tests.dll'
    run([a.dotnet, tests, *graphs])
    # Native reader failure leaves no usable normalized graph.
    malformed = out / 'malformed.gcdump'
    malformed.write_bytes(b'This is not a heap dump')
    result = subprocess.run([a.dotnet, str(worker), str(malformed), str(out/'malformed.htgraph')], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode != 0 and not (out/'malformed.htgraph').exists()
    # The desktop importer runs over the same known leak and fixed captures as the command line.
    run([a.dotnet, root/'tests/HeapTrail.ImportTests/bin/Release/net10.0/HeapTrail.ImportTests.dll',
         out/'baseline.gcdump', out/'growth.gcdump', out/'fixed.gcdump', malformed])

    # Exercise the user-facing command, not just the worker and graph classes.
    cli = root / 'src/HeapTrail.Cli/bin/Release/net10.0/HeapTrail.Cli.exe'
    args = [str(cli), 'compare', str(out/'baseline.gcdump'), str(out/'growth.gcdump'), '--filter', 'LeakedWindow', '--limit', '5']
    result = subprocess.run(args, capture_output=True, text=True, check=True, timeout=180, creationflags=flags)
    actual = json.loads(result.stdout)
    assert actual['schema_version'] == 1 and not actual['synthetic'], actual
    assert len(actual['rows']) == 1 and actual['rows'][0]['object_delta'] == 24, actual
    # Non-sampled captures must say so; every capture carries its reader warning.
    assert actual['sampled'] is False and len(actual['warnings']) == 1 and 'captured graph' in actual['warnings'][0], actual

    # Growth followed by the fix: the same captures the desktop importer just read.
    for type_name, expected_delta in (('HeapTrail.Fixtures.LeakedWindow', -24), ('HeapTrail.Fixtures.CachedEntry', 0)):
        result = subprocess.run([str(cli), 'compare', str(out/'growth.gcdump'), str(out/'fixed.gcdump'), '--filter', type_name, '--limit', '5'],
                                capture_output=True, text=True, check=True, timeout=300, creationflags=flags)
        actual = json.loads(result.stdout)
        # Filters are substring matches; assert the exact type row (CachedEntry also matches CachedEntry[]).
        row = next((row for row in actual['rows'] if row['type'] == type_name), None)
        assert row is not None and row['object_delta'] == expected_delta, actual
        if type_name.endswith('CachedEntry'):
            assert row['shallow_byte_delta'] == 0, actual
    result = subprocess.run([str(cli), 'compare', str(out/'baseline.gcdump'), str(out/'fixed.gcdump'), '--filter', 'LeakedWindow', '--limit', '5'],
                            capture_output=True, text=True, check=True, timeout=180, creationflags=flags)
    actual = json.loads(result.stdout)
    assert actual['rows'][0]['object_delta'] == 0, actual
    note('PASS command-line comparison of growth, fixed and baseline captures')

    # The synthetic demo reports its own nature through the same markers.
    result = subprocess.run([str(cli), 'demo', '--limit', '10'], capture_output=True, text=True, check=True, timeout=60, creationflags=flags)
    actual = json.loads(result.stdout)
    assert actual['synthetic'] is True and actual['sampled'] is False, actual
    assert any('Synthetic demonstration' in warning for warning in actual['warnings']), actual
    assert next(row for row in actual['rows'] if row['type'] == 'Example.WindowViewModel')['object_delta'] == 24, actual
    note('PASS command-line demo with synthetic markers')

    result = subprocess.run([str(cli), 'compare', str(malformed), str(malformed)], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode == 1 and not result.stdout and 'Could not import snapshot' in result.stderr, result
    for command in ([str(cli), 'instances', str(malformed), '--filter', 'LeakedWindow'],
                    [str(cli), 'references', str(malformed), '--node', '1']):
        result = subprocess.run(command, capture_output=True, text=True, timeout=30, creationflags=flags)
        assert result.returncode == 1 and not result.stdout and 'Could not import snapshot' in result.stderr, (command, result.stderr)
    note('PASS malformed input fails clearly in every command')

    # Invalid arguments exit 2 with usage guidance and no partial JSON.
    result = subprocess.run([str(cli), 'compare', str(out/'baseline.gcdump')], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode == 2 and not result.stdout and 'Run HeapTrail.Cli --help' in result.stderr, result
    result = subprocess.run([str(cli), 'instances', str(out/'baseline.gcdump')], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode == 2 and not result.stdout and 'instances requires --filter TEXT.' in result.stderr, result
    note('PASS invalid arguments exit with usage guidance')

    sample = out / 'growth.gcdump'
    result = subprocess.run([str(cli), 'instances', str(sample), '--filter', 'LeakedWindow', '--limit', '1'], capture_output=True, text=True, check=True, timeout=90, creationflags=flags)
    instances = json.loads(result.stdout)
    assert instances['truncated'] and len(instances['rows']) == 1, instances
    assert instances['sampled'] is False and instances['warning'], instances
    node = instances['rows'][0]
    result = subprocess.run([str(cli), 'references', str(sample), '--node', str(node['id']), '--limit', '1'], capture_output=True, text=True, check=True, timeout=90, creationflags=flags)
    refs = json.loads(result.stdout)
    assert refs['node'] == node and refs['path_length'] >= 1 and 'address' not in refs['node'], refs
    assert refs['sampled'] is False and refs['warning'], refs
    note('PASS command-line instance and reference inspection')

    # A real larger capture: measure the reader before any preview limit is considered.
    proc.stdin.write('large\n'); proc.stdin.flush()
    assert proc.stdout.readline().startswith('READY ')
    large = out / 'large.gcdump'
    run([a.gcdump, 'collect', '-p', proc.pid, '-o', large, '-t', '120'])
    assert large.stat().st_size < 268_435_456, 'large capture exceeds the 256 MiB input limit'
    report = subprocess.run([a.gcdump, 'report', str(large)], capture_output=True, text=True, check=True, timeout=120, creationflags=flags).stdout
    byte_rows = '\n'.join(line for line in report.splitlines() if 'Byte' in line)[:1200]
    assert re.search(r'(?m)^\s+[\d,]+\s+\d{1,3}(?:,\d{3})+\s+System\.Byte\[\]', report), \
        f'expected at least 100k System.Byte[] rows in the large report; Byte rows: [{byte_rows}]'
    run_measured([a.dotnet, str(worker), large, out/'large.htgraph'], 'large')
    started = time.time()
    result = subprocess.run([str(cli), 'compare', str(out/'growth.gcdump'), str(large), '--limit', '5'],
                            capture_output=True, text=True, check=True, timeout=300, creationflags=flags)
    note(f"MEASURE cli-compare-large: elapsed_s={time.time() - started:.1f}")
    actual = json.loads(result.stdout)
    assert actual['after']['objects'] >= 250_000, actual
    assert actual['truncated'] is True and len(actual['rows']) == 5, actual
    assert isinstance(actual['sampled'], bool) and (not actual['sampled'] or actual['warnings']), actual
    top = actual['rows'][0]
    assert 'System.Byte[]' in top['type'] and top['object_delta'] >= 100_000, actual
    note('PASS large capture import, comparison and partial-result markers')

    # A canceled comparison reports cancellation, not a partial JSON result.
    env = dict(os.environ, HEAPTRAIL_TEST_CANCEL='1')
    result = subprocess.run([str(cli), 'compare', str(out/'baseline.gcdump'), str(out/'growth.gcdump')],
                            capture_output=True, text=True, env=env, timeout=120, creationflags=flags)
    assert result.returncode == 130 and not result.stdout and 'Comparison canceled.' in result.stderr, (result.returncode, result.stderr)
    note('PASS canceled command-line comparison reports cancellation')
    if hasattr(subprocess, 'CREATE_NEW_PROCESS_GROUP') and hasattr(signal, 'CTRL_C_EVENT'):
        live = subprocess.Popen([str(cli), 'compare', str(out/'baseline.gcdump'), str(large)], cwd=root,
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True,
                                creationflags=subprocess.CREATE_NEW_PROCESS_GROUP)
        lines, live_out = [], []
        def drain(stream, sink):
            for line in stream: sink.append(line)
        threads = [threading.Thread(target=drain, args=(live.stderr, lines), daemon=True),
                   threading.Thread(target=drain, args=(live.stdout, live_out), daemon=True)]
        for thread in threads: thread.start()
        deadline = time.time() + 60
        while not lines and live.poll() is None and time.time() < deadline: time.sleep(0.1)
        delivered = bool(lines)
        if delivered:
            try: live.send_signal(signal.CTRL_C_EVENT)
            except OSError: delivered = False
            # Some runners disable Ctrl+C for new process groups; Ctrl+Break still reaches the group.
            if delivered and hasattr(signal, 'CTRL_BREAK_EVENT'):
                for _ in range(50):
                    if live.poll() is not None or time.time() > deadline + 5: break
                    time.sleep(0.1)
                if live.poll() is None:
                    try: live.send_signal(signal.CTRL_BREAK_EVENT)
                    except OSError: pass
        if not delivered:
            if live.poll() is None: live.kill()
            live.wait(timeout=60)
            for thread in threads: thread.join(timeout=10)
            note('SKIP live console-signal delivery: console unavailable or no reader progress observed')
        else:
            try:
                live.wait(timeout=90)
            except subprocess.TimeoutExpired:
                stuck_err, stuck_out = list(lines), ''.join(live_out)
                if live.poll() is None: live.kill()
                live.wait(timeout=30)
                for thread in threads: thread.join(timeout=10)
                raise RuntimeError('live console signal: the command-line process was still running after 90 seconds; '
                                   f'stderr={stuck_err[:20]!r} stdout_tail={stuck_out[-600:]!r}')
            for thread in threads: thread.join(timeout=10)
            stdout_text = ''.join(live_out)
            if live.returncode == 130 and any('Comparison canceled.' in line for line in lines) and stdout_text == '':
                note('PASS live console signal cancels the command-line comparison with a clear result')
            elif live.returncode == 0 and stdout_text:
                note('SKIP live console-signal delivery: this runner did not honor the signal; '
                      'the deterministic cancellation check above still applies')
            else:
                raise RuntimeError(f'live console signal: unexpected result; returncode={live.returncode} '
                                   f'stderr={lines[:20]!r} stdout_tail={stdout_text[-400:]!r}')

    # Older runtime: the same leak/fix captures from a .NET 8 fixture process.
    if legacy_ready:
        proc2 = subprocess.Popen([a.dotnet, str(legacy_fixture)], cwd=root, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, creationflags=flags)
        try:
            assert proc2.stdout.readline().startswith('READY ')
            for name, command in [('baseline8', None), ('growth8', 'grow')]:
                if command:
                    proc2.stdin.write(command + '\n'); proc2.stdin.flush()
                    assert proc2.stdout.readline().startswith('READY ')
                capture = out / (name + '.gcdump')
                run([a.gcdump, 'collect', '-p', proc2.pid, '-o', capture, '-t', '60'])
                report = subprocess.run([a.gcdump, 'report', str(capture)], capture_output=True, text=True, check=True, timeout=60, creationflags=flags).stdout
                expected = 25 if name == 'growth8' else 1
                assert re.search(r'(?m)^\s+24\s+' + str(expected) + r'\s+HeapTrail\.Fixtures\.LeakedWindow\s', report), report
                assert re.search(r'(?m)^\s+24\s+4\s+HeapTrail\.Fixtures\.CachedEntry\s', report), report
            started = time.time()
            result = subprocess.run([str(cli), 'compare', str(out/'baseline8.gcdump'), str(out/'growth8.gcdump'), '--filter', 'LeakedWindow', '--limit', '5'],
                                    capture_output=True, text=True, check=True, timeout=300, creationflags=flags)
            note(f"MEASURE cli-compare-net8: elapsed_s={time.time() - started:.1f}")
            actual = json.loads(result.stdout)
            assert actual['schema_version'] == 1 and not actual['synthetic'], actual
            assert len(actual['rows']) == 1 and actual['rows'][0]['object_delta'] == 24, actual
            note('PASS .NET 8 runtime capture comparison')
        finally:
            if proc2.poll() is None:
                proc2.stdin.write('exit\n'); proc2.stdin.flush()
                try: proc2.wait(timeout=10)
                except subprocess.TimeoutExpired: proc2.kill(); proc2.wait()
    else:
        note('SKIP .NET 8 runtime capture: no .NET 8 runtime installed (CI installs one)')

    note('PASS real capture integration, malformed-reader failure and cancellation')
finally:
    if proc.poll() is None:
        proc.stdin.write('exit\n'); proc.stdin.flush()
        try: proc.wait(timeout=10)
        except subprocess.TimeoutExpired: proc.kill(); proc.wait()
