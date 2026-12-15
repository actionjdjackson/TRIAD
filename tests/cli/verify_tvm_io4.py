#!/usr/bin/env python3
"""TVM-IO4: compile each image once, verify numerical array invocation and preserve evidence."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]
MAX = (3**27 - 1)//2


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    vm = ROOT/'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
    if not vm.is_file():
        raise SystemExit(f'Build Release first: {vm}')
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)

    def run(command, data=None):
        command = [str(x) for x in command]
        r = subprocess.run(command, input=None if data is None else data.encode('utf-8'),
                           capture_output=True, timeout=90)
        rec = dict(command=command, input=data, exit=r.returncode,
                   stdout=r.stdout.decode('utf-8'), stderr=r.stderr.decode('utf-8'))
        with (out/'commands.jsonl').open('a', encoding='utf-8') as f:
            f.write(json.dumps(rec, ensure_ascii=True)+'\n')
        return rec

    programs = {
        'mixed': '''func main(a: [ti<27>], t: [trit], b: [bool], f: [tf<21,6>], label: string) -> ti<12> {
    print(label); print(a); print(t); print(b); print(f); print(a.count); return 7;
}\n''',
        'copy': '''func main(a: [ti<27>], b: [ti<27>]) -> ti<27> {
    var local: [ti<27>] = a; local[0] = 99; print(local); print(a); return b[0];
}\n''',
        'add': '''func main(a: [ti<27>]) -> ti<27> { print(a[0]); return a[0] + a[1]; }\n''',
        'floatadd': '''func main(a: [tf<21,6>]) -> tf<21,6> { return a[0] + a[1]; }\n''',
    }
    sources = {}
    for name, text in programs.items():
        path = out/(name+'.triad')
        path.write_text(text, encoding='utf-8')
        sources[name] = path
    hashes, counts = {}, {}
    for profile, options in [('bump', []), ('compact', ['--compact-buffer']), ('packed', ['--compact-buffer'])]:
        images = {}
        for name, source in sources.items():
            image = out/f'{"compact" if profile == "packed" else profile}-{name}.tvm'
            if profile != 'packed':
                r = run(['dotnet', vm, 'compile', source, '-o', image, '--typed-entry', *options])
                assert r['exit'] == 0, r
            images[name] = image
        hashes[profile] = {name: sha(image) for name, image in images.items()}
        count = 0

        def check(name, tokens, stdout, outcome, *, stdin=False):
            nonlocal count
            command = ['dotnet', vm, 'run', images[name]]
            if profile == 'packed':
                command.append('--packed-allocator')
            if stdin:
                data = str(len(tokens))+'\r\n'+'\r\n'.join(tokens)
                r = run(command, data)
            else:
                r = run([*command, '--', *tokens])
            assert r['stdout'] == stdout, r
            if outcome.startswith('HALT '):
                assert r['exit'] == 0 and re.search(re.escape(outcome)+r' steps=', r['stderr']), r
            elif outcome.startswith('EXIT '):
                assert r['exit'] == 1 and outcome+' steps=' in r['stderr'], r
            else:
                assert r['exit'] == 1 and outcome+' at pc=' in r['stderr'], r
            assert sha(images[name]) == hashes[profile][name], 'compiled image changed'
            if profile != 'bump' and not outcome.startswith('TRAP '):
                m = re.search(r'HEAP live=(\d+) pinned=(\d+)',r['stderr'])
                assert m and m[1] == m[2], r
            count += 1

        def mixed(a, t, b, f, label):
            return [a,t,b,f,json.dumps(label,ensure_ascii=True)]

        valid = mixed(f'[-{MAX},0,{MAX}]','[-1,0,1]','[true,false]','[1,0,-2,"nan","+inf","-inf"]','sensor😀')
        check('mixed', valid, f'sensor😀\n[-{MAX}, 0, {MAX}]\n[-1, 0, 1]\n[true, false]\n[1, 0, -2, nan, +inf, -inf]\n3\n', 'HALT result=7')
        empty = mixed('[]','[]','[]','[]','')
        check('mixed', empty, '\n[]\n[]\n[]\n[]\n0\n','HALT result=7')
        check('mixed', empty, '\n[]\n[]\n[]\n[]\n0\n','HALT result=7',stdin=True)
        for i, bad, status in [(0,'[1,]',16),(0,'[[1]]',16),(0,'["1"]',16),(0,'[null]',16),
                               (0,f'[{MAX+1}]',14),(1,'[2]',14),(2,'[1]',16),
                               (3,'["1"]',16),(3,'[1e2]',16),(3,'["\\uD800"]',16),
                               (4,'"\\uD800"',16),(0,'['+','.join(['0']*4095)+']',17),
                               (0,' '*32769,17)]:
            tokens = empty.copy()
            # Ensure earlier arguments have allocated real objects when rejecting later ones.
            if i != 0:
                tokens[0] = '[7]'
            tokens[i] = bad
            check('mixed', tokens, '',f'EXIT code={status}')
        check('mixed', empty[:-1], '', 'EXIT code=15')
        big = '['+','.join(['0']*2400)+']'
        check('mixed', mixed(big,big,'[]','[]',''), '', 'EXIT code=17')
        for x,y in [(7,8),(-8,0)]:
            token = f'[{x},{y}]'
            check('copy',[token,token],f'[99, {y}]\n[{x}, {y}]\n',f'HALT result={x}')
        for a,b in [(MAX,-MAX),(MAX-1,1),(-MAX+1,-1),(MAX,1),(-MAX,-1)]:
            outcome = 'TRAP ArithmeticOverflow' if abs(a+b)>MAX else f'HALT result={a+b}'
            check('add',[f'[{a},{b}]'],f'{a}\n',outcome)
        check('add',[f'[0,{MAX+1}]'],'','EXIT code=14')
        for token, expected in [('[1,2]','3'),('[-1,1]','0'),('["+inf","-inf"]','nan'),('["nan",1]','nan')]:
            check('floatadd',[token],'',f'HALT result={expected}')
        assert count == 30, count
        counts[profile] = count
    assert hashes['compact'] == hashes['packed']
    summary = dict(passed=sum(counts.values()), per_profile=counts, image_hashes=hashes,
                   source_hashes={name:sha(path) for name,path in sources.items()},
                   vm_sha256=sha(vm), artifacts_unchanged=True)
    (out/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
    print(json.dumps(summary,indent=2))


if __name__ == '__main__':
    main()
