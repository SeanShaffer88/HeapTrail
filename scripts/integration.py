"""Capture only HeapTrail's own fixture and verify growth/fix. Requires dotnet-gcdump."""
import argparse
import json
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
for project in ['tests/HeapTrail.Fixtures', 'src/HeapTrail.Worker', 'tests/HeapTrail.Tests', 'tests/HeapTrail.ImportTests', 'src/HeapTrail.Cli']:
    run([a.dotnet, 'build', project, '-c', 'Release', '-m:1'])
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

    # Exercise the user-facing command, not just the worker and graph classes.
    cli = root / 'src/HeapTrail.Cli/bin/Release/net10.0/HeapTrail.Cli.exe'
    args = [str(cli), 'compare', str(out/'baseline.gcdump'), str(out/'growth.gcdump'), '--filter', 'LeakedWindow', '--limit', '5']
    result = subprocess.run(args, capture_output=True, text=True, check=True, timeout=180, creationflags=flags)
    actual = json.loads(result.stdout)
    assert actual['schema_version'] == 1 and not actual['synthetic'], actual
    assert len(actual['rows']) == 1 and actual['rows'][0]['object_delta'] == 24, actual

    result = subprocess.run([str(cli), 'compare', str(malformed), str(malformed)], capture_output=True, text=True, timeout=30, creationflags=flags)
    assert result.returncode == 1 and not result.stdout and 'Could not import snapshot' in result.stderr, result
    print('PASS command-line comparison, JSON and malformed-input exit')

    sample = out / 'growth.gcdump'
    result = subprocess.run([str(cli), 'instances', str(sample), '--filter', 'LeakedWindow', '--limit', '1'], capture_output=True, text=True, check=True, timeout=90, creationflags=flags)
    instances = json.loads(result.stdout)
    assert instances['truncated'] and len(instances['rows']) == 1, instances
    node = instances['rows'][0]
    result = subprocess.run([str(cli), 'references', str(sample), '--node', str(node['id']), '--limit', '1'], capture_output=True, text=True, check=True, timeout=90, creationflags=flags)
    refs = json.loads(result.stdout)
    assert refs['node'] == node and refs['path_length'] >= 1 and 'address' not in refs['node'], refs
    print('PASS command-line instance and reference inspection')

    print('PASS real capture integration and malformed-reader failure')
finally:
    if proc.poll() is None:
        proc.stdin.write('exit\n'); proc.stdin.flush()
        try: proc.wait(timeout=10)
        except subprocess.TimeoutExpired: proc.kill(); proc.wait()

