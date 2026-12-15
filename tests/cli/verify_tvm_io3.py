#!/usr/bin/env python3
"""TVM-IO3: actual process verification; preserve bytes, logs and image hashes."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    vm = ROOT / 'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
    if not vm.is_file():
        raise SystemExit(f'Build Release first: {vm}')
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    def run(command, data=None):
        command = [str(x) for x in command]
        r = subprocess.run(command, input=None if data is None else data.encode('utf-8'), capture_output=True, timeout=90)
        record = dict(command=command, input=data, exit=r.returncode,
                      stdout=r.stdout.decode('utf-8'), stderr=r.stderr.decode('utf-8'))
        with (out/'commands.jsonl').open('a', encoding='utf-8') as f:
            f.write(json.dumps(record, ensure_ascii=True)+'\n')
        return record
    src = out/'text.triad'
    src.write_text('func main(s: string, c: char) -> ti<12> { print(s); print(c); print(s.count); return 7; }\n', encoding='utf-8')
    hashes = {}
    counts = {}
    for profile, options in [('bump', []), ('compact', ['--compact-text']), ('packed', ['--compact-text'])]:
        image = out/('compact.tvm' if profile == 'packed' else profile+'.tvm')
        if profile != 'packed':
            r = run(['dotnet', vm, 'compile', src, '-o', image, '--typed-entry', *options])
            assert r['exit'] == 0, r
        fixed = sha(image)
        hashes[profile] = fixed
        command = ['dotnet', vm, 'run', image] + (['--packed-allocator'] if profile == 'packed' else [])
        count = 0
        for s, c in [('Aπא中😀', '😀'), ('', '\0'), ('a\r\n\0b', '\n'), ('e\u0301', 'é'), ('ab😀', 'λ'), ('"\\/', '\t')]:
            for escaped in [False, True]:
                tokens = [json.dumps(v, ensure_ascii=escaped) for v in (s,c)]
                r = run([*command, '--', *tokens])
                assert r['exit'] == 0 and re.search(r'HALT result=7 steps=',r['stderr']), r
                assert r['stdout'] == f'{s}\n{c}\n{len(s)}\n', r
                assert sha(image) == fixed, 'image changed'
                count += 1
        for tokens,status in [(['"abc"','""'],14),(['"abc"','"ab"'],14),(['"abc"','"\\uD800"'],16),
                              (['"\\uDC00"','"x"'],16),(['null','"x"'],16),(['"abc"'],15),
                              (['"'+('a'*13000)+'"','"x"'],17)]:
            r = run([*command,'--',*tokens])
            assert r['exit'] == 1 and f'EXIT code={status} steps=' in r['stderr'] and r['stdout'] == '', r
            assert sha(image) == fixed, 'image changed'
            count += 1
        r = run(command, '2\r\n"ab\\uD83D\\uDE00"\r\n"\\u03bb"')
        assert r['exit'] == 0 and r['stdout'] == 'ab😀\nλ\n3\n', r
        assert sha(image) == fixed, 'image changed'
        counts[profile] = count + 1
    assert hashes['compact'] == hashes['packed']
    summary = dict(passed=sum(counts.values()), per_profile=counts, image_hashes=hashes,
                   vm_sha256=sha(vm), source_sha256=sha(src), artifacts_unchanged=True)
    (out/'summary.json').write_text(json.dumps(summary, indent=2)+'\n')
    print(json.dumps(summary, indent=2))

if __name__ == '__main__':
    main()
