#!/usr/bin/env python3
"""TVM-IO5: verify char arrays and compact string arrays using immutable images."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[2]


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def token(values):
    return json.dumps(values, ensure_ascii=True)


def quote(value, char=False):
    delimiter = "'" if char else '"'
    escapes = {'\0': r'\0', '\n': r'\n', '\r': r'\r', '\t': r'\t'}
    return delimiter + ''.join('\\'+c if c in (delimiter, '\\') else escapes[c] if c in escapes
                               else r'\u{'+format(ord(c), 'X')+'}' if ord(c) < 32 or ord(c) == 127 else c
                               for c in value) + delimiter


def display(values, char=False):
    return '['+', '.join(quote(v, char) for v in values)+']\n'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', type=Path, required=True)
    args = parser.parse_args()
    vm = ROOT/'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
    if not vm.is_file():
        raise SystemExit(f'Build Release first: {vm}')
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    sources = {}
    for name, text in {
        'chars': 'func main(a: [char]) -> ti<12> { print(a); print(a.count); return 7; }\n',
        'strings': 'func main(a: [string], b: [string]) -> ti<12> { print(a); print(b); return 7; }\n',
        'copy': '''func main(a: [string], replacement: string) -> ti<12> {
    var local: [string] = a; let saved: string = local[0]; local[0] = replacement;
    print(local); print(a); print(saved); return 7;
}\n''',
    }.items():
        sources[name] = out/(name+'.triad')
        sources[name].write_text(text, encoding='utf-8')

    def run(command, data=None):
        command = [str(x) for x in command]
        r = subprocess.run(command, input=None if data is None else data.encode('utf-8'),
                           capture_output=True, timeout=120)
        rec = dict(command=command, input=data, exit=r.returncode,
                   stdout=r.stdout.decode('utf-8'), stderr=r.stderr.decode('utf-8'))
        with (out/'commands.jsonl').open('a', encoding='utf-8') as f:
            f.write(json.dumps(rec, ensure_ascii=True)+'\n')
        return rec

    hashes, counts = {}, {}
    for profile in ('bump', 'compact', 'packed'):
        names = ['chars'] if profile == 'bump' else ['chars', 'strings', 'copy']
        images = {}
        for name in names:
            image = out/f'{"compact" if profile == "packed" else profile}-{name}.tvm'
            if profile != 'packed':
                options = [] if profile == 'bump' else ['--compact-buffer']
                rec = run(['dotnet', vm, 'compile', sources[name], '-o', image, '--typed-entry', *options])
                assert rec['exit'] == 0, rec
            images[name] = image
        hashes[profile] = {name: sha(image) for name, image in images.items()}
        counts[profile] = {'char': 0, 'string': 0}

        def check(name, tokens, stdout, status=None, *, stdin=False):
            cmd = ['dotnet', vm, 'run', images[name]]
            if profile == 'packed':
                cmd.append('--packed-allocator')
            rec = run(cmd, str(len(tokens))+'\n'+'\n'.join(tokens)+'\n') if stdin else run([*cmd, '--', *tokens])
            assert rec['stdout'] == stdout, rec
            if status is None:
                assert rec['exit'] == 0 and 'HALT result=7 steps=' in rec['stderr'], rec
            else:
                assert rec['exit'] == 1 and f'EXIT code={status} steps=' in rec['stderr'], rec
            assert sha(images[name]) == hashes[profile][name], 'compiled image changed'
            if profile != 'bump':
                match = re.search(r'HEAP live=(\d+) pinned=(\d+)', rec['stderr'])
                assert match and match[1] == match[2], rec
            counts[profile]['char' if name == 'chars' else 'string'] += 1

        for values in ([], ['A','λ','中','😀'], ['\0','\n','\t',"'",'\\','\x7f'], ['\u0301','\U0010ffff']):
            check('chars', [token(values)], display(values, True)+str(len(values))+'\n')
        for bad, code in [(' [""]',14), ('["e\\u0301"]',14), ('[65]',16), ('[null]',16),
                          ('["\\uD800"]',16), ('[["A"]]',16), ('["A",]',16)]:
            check('chars', [bad], '', code)
        check('chars', [], '', 15)
        if profile == 'bump':
            continue
        for a,b in [([],[]), (['','😀'],['世界','e\u0301']), (['a,b','\0\n"\\'],['\x7f','\U0010ffff']),
                    (['é'],['e\u0301'])]:
            check('strings', [token(a),token(b)], display(a)+display(b), stdin=(a==[]))
        for a,replacement in [(['old😀',''], '世界'), (['\0\n','same'], 'same')]:
            check('copy', [token(a),token(replacement)], display([replacement,*a[1:]])+display(a)+a[0]+'\n')
        for bad, code in [('[null]',16), ('[1]',16), ('[true]',16), ('[["x"]]',16),
                          ('["x",]',16), ('["x","\\uD800"]',16), (' '*32769,17)]:
            check('strings', [token(['prior']),bad], '', code)
        check('strings', ['[]'], '', 15)
        # The second array is individually admissible but exceeds available
        # RAM after its descriptor and first child have been allocated.
        check('strings', [token(['a'*9000]), token(['x','b'*5000])], '', 17)
        check('strings', ['[]',token(['z'*13000])], '', 17)
    rejection = run(['dotnet', vm, 'compile', sources['strings'], '-o', out/'unsupported.tvm', '--typed-entry'])
    assert rejection['exit'] == 2 and 'UnsupportedEntryTarget' in rejection['stderr'], rejection
    assert not (out/'unsupported.tvm').exists()
    assert hashes['compact'] == hashes['packed']
    assert counts == {'bump': {'char': 12, 'string': 0}, 'compact': {'char': 12, 'string': 16},
                      'packed': {'char': 12, 'string': 16}}, counts
    summary = dict(passed=sum(sum(x.values()) for x in counts.values()), per_profile=counts,
                   capability_rejections=1, image_hashes=hashes, source_hashes={k:sha(v) for k,v in sources.items()},
                   vm_sha256=sha(vm), artifacts_unchanged=True)
    (out/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
    print(json.dumps(summary,indent=2))


if __name__ == '__main__':
    main()
