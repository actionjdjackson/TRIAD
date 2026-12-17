#!/usr/bin/env python3
"""Verify F2 range/mixed arithmetic and array input with fixed serialized VM images."""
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

    def run(cmd):
        cmd = [str(x) for x in cmd]
        r = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', timeout=90)
        rec = dict(command=cmd, exit=r.returncode, stdout=r.stdout, stderr=r.stderr)
        with (out / 'commands.jsonl').open('a', encoding='utf-8') as log:
            log.write(json.dumps(rec, ensure_ascii=True) + '\n')
        return rec

    programs = {
        'range': 'func main(a: float, b: float) -> float { print(a); return a + b; }\n',
        'mixed': 'func main(a: tf<21,6>, b: float) -> float { print(a); return tf<18,9>(a) + b; }\n',
        'array': 'func main(a: [float], b: [tf<21,6>]) -> float { print(a); print(b); return a[0] + a[1]; }\n',
        'legacy': 'func main(a: tf<21,6>, b: tf<21,6>) -> tf<21,6> { print(a); return a + b; }\n',
    }
    sources = {}
    for name, text in programs.items():
        path = out / (name + '.triad')
        path.write_text(text, encoding='utf-8')
        sources[name] = path
    counts, image_hashes = {}, {}
    for profile in ('bump', 'compact', 'packed'):
        images = {}
        for name, source in sources.items():
            image = out / f'{"compact" if profile == "packed" else profile}-{name}.tvm'
            if profile != 'packed':
                opts = ['--compact-buffer'] if profile == 'compact' else []
                r = run(['dotnet', vm, 'compile', source, '-o', image, '--typed-entry', *opts])
                assert r['exit'] == 0, r
            header = image.read_text(encoding='utf-8').splitlines()
            assert header[0] == ('TRIADVM 2' if name == 'legacy' else 'TRIADVM 4'), header[:3]
            assert header[2] == ('result tf<21,6>' if name == 'legacy' else 'result tf<18,9>'), header[:3]
            images[name] = image
        image_hashes[profile] = {k: sha(v) for k, v in images.items()}
        count = 0

        def check(name, tokens, printed, outcome):
            nonlocal count
            opts = ['--packed-allocator'] if profile == 'packed' else []
            rec = run(['dotnet', vm, 'run', images[name], *opts, '--', *tokens])
            assert rec['stdout'] == printed, rec
            assert rec['exit'] == (0 if outcome.startswith('HALT') else 1), rec
            assert re.search(re.escape(outcome) + r' steps=\d+', rec['stderr']), rec
            assert sha(images[name]) == image_hashes[profile][name], 'image changed'
            if profile != 'bump' and name == 'array':
                heap = re.search(r'HEAP live=(\d+) pinned=(\d+)', rec['stderr'])
                assert heap and heap[1] == heap[2], rec
            count += 1

        for name in ('range', 'mixed', 'legacy'):
            for a, b, result in [('1','2','3'),('-2','2','0'),('0','-1','-1'),('+inf','-inf','nan'),('nan','1','nan')]:
                check(name, [a,b], a+'\n', 'HALT result='+result)
        check('range',['1','bad'],'','EXIT code=16')
        check('range',['1'],'','EXIT code=15')
        check('range',['1','1'+'0'*5000],'','EXIT code=14')
        check('array',['[1,2,0]','[3,4]'],'[1, 2, 0]\n[3, 4]\n','HALT result=3')
        check('array',['["+inf","-inf"]','[]'],'[+inf, -inf]\n[]\n','HALT result=nan')
        check('array',['[-2,2]','[0]'],'[-2, 2]\n[0]\n','HALT result=0')
        check('array',['[1,"oops"]','[]'],'','EXIT code=16')
        check('array',['[1,2]','[null]'],'','EXIT code=16')
        check('array',['[1,2]','[1,'+'1'+'0'*5000+']'],'','EXIT code=14')
        counts[profile] = count
    summary = dict(passed=sum(counts.values()), per_profile=counts, vm_sha256=sha(vm),
                   image_hashes=image_hashes, source_hashes={k: sha(v) for k, v in sources.items()}, artifacts_unchanged=True)
    (out / 'summary.json').write_text(json.dumps(summary, indent=2)+'\n', encoding='utf-8')
    print(json.dumps(summary, indent=2))


if __name__ == '__main__':
    main()
