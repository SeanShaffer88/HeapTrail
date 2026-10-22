"""Capture only HeapTrail's own fixture and verify growth/fix. Requires dotnet-gcdump."""
import argparse
import pathlib
import re
import subprocess

p = argparse.ArgumentParser()
p.add_argument('--dotnet', default='dotnet')
p.add_argument('--gcdump', default='dotnet-gcdump')
p.add_argument('--output', default='artifacts/integration')
a = p.parse_args()
root = pathlib.Path(__file__).resolve().parents[1]
out = (root / a.output).resolve()
out.mkdir(parents=True, exist_ok=True)
flags = subprocess.CREATE_NO_WINDOW if hasattr(subprocess, 'CREATE_NO_WINDOW') else 0
def run(args):
    result = subprocess.run([str(x) for x in args], cwd=root, capture_output=True, text=True, timeout=180, creationflags=flags)
    print(result.stdout, end='')
    if result.stderr: print(result.stderr, end='')
    result.check_returncode()
for project in ['tests/HeapTrail.Fixtures', 'src/HeapTrail.Worker', 'tests/HeapTrail.Tests', 'tests/HeapTrail.ImportTests']:
    run([a.dotnet, 'build', project, '-c', 'Release'])
fixture = root / 'tests/HeapTrail.Fixtures/bin/Release/net10.0/HeapTrail.Fixtures.dll'
worker = root / 'src/HeapTrail.Worker/bin/Release/net10.0/HeapTrail.Worker.dll'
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
        run([a.dotnet, str(worker), capture, graph])
        graphs.append(graph)
    tests = root / 'tests/HeapTrail.Tests/bin/Release/net10.0/HeapTrail.Tests.dll'
    run([a.dotnet, tests, *graphs])
    # Native reader failure leaves no usable normalized graph.
    malformed = out / 'malformed.gcdump'
    malformed.write_bytes(b'This is not a heap dump')
    result = subprocess.run([a.dotnet, str(worker), str(malformed), str(out/'malformed.htgraph')], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode != 0 and not (out/'malformed.htgraph').exists()
    run([a.dotnet, root/'tests/HeapTrail.ImportTests/bin/Release/net10.0/HeapTrail.ImportTests.dll', out/'growth.gcdump', malformed])
    print('PASS real capture integration and malformed-reader failure')
finally:
    if proc.poll() is None:
        proc.stdin.write('exit\n'); proc.stdin.flush()
        try: proc.wait(timeout=10)
        except subprocess.TimeoutExpired: proc.kill(); proc.wait()

