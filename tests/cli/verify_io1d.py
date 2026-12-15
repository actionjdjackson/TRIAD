#!/usr/bin/env python3
"""Run after building TRIAD.Cli in Release. No third-party dependencies."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--dll', type=Path,
                        default=ROOT / 'src/TRIAD.Cli/bin/Release/net10.0/triad.dll')
    args = parser.parse_args()
    dll = args.dll.resolve(strict=True)
    passed = 0
    with tempfile.TemporaryDirectory(prefix='triad-io1d-') as tmp:
        tmp = Path(tmp)

        def call(source, values=(), *, options=(), status=0, stdout='', error=None,
                 command='run', sep=True, tir=False):
            nonlocal passed
            file = tmp / ('test.tir' if tir else 'test.triad')
            file.write_text(source, encoding='utf-8')
            cmd = ['dotnet', str(dll), command, str(file)]
            if tir:
                cmd.append('--tir')
            cmd.extend(options)
            if error is not None:
                cmd.append('--json-diagnostics')
            if sep:
                cmd.extend(['--', *values])
            r = subprocess.run(cmd, capture_output=True, encoding='utf-8', timeout=60)
            if r.returncode != status or (stdout is not None and r.stdout != stdout):
                raise AssertionError((cmd, r.returncode, r.stdout, r.stderr, status, stdout))
            if error is not None:
                record = json.loads(r.stderr)
                actual = tuple(record.get(k) for k in ('code', 'stage', 'argumentIndex', 'elementIndex'))
                if actual != error:
                    raise AssertionError((cmd, actual, error, record))
            elif status == 0 and r.stderr:
                raise AssertionError((cmd, r.stderr))
            passed += 1

        add = 'func main(a: ti<2>, b: ti<2>) -> ti<2> { return a + b; }'
        call(add, ['3', '1'], stdout='4 : ti<2>\n')
        call(add, ['-4', '4'], options=['100'], stdout='0 : ti<2>\n')
        call(add, ['3', '2'], status=1, error=('ExecutionOverflow','execution',None,None))
        call(add, ['5','1'], status=2, error=('ArgumentRange','construction',0,None))
        call(add, ['3'], status=2, error=('ArgumentCount','construction',None,None))
        call(add, ['abc','1'], status=2, error=('ArgumentParse','construction',0,None))
        call(add, [], sep=False, status=2, error=('ArgumentCount','construction',None,None))
        call(add, sep=False, command='check', stdout='TRIAD and generated TIR validated.\n')
        call(add, sep=False, command='emit-tir', stdout=None)
        call(add, command='check', status=2, error=('SetupError','setup',None,None))
        call(add, sep=False, command='emit-native', status=2,
             error=('UnsupportedEntryTarget','setup',None,None))
        lazy = 'func main(s: trit, x: ti<2>) -> ti<2> { return s : x - 1 : 0 : x + 1; }'
        call(lazy, ['0','4'], stdout='0 : ti<2>\n')
        call(lazy, ['1','4'], status=1, error=('ExecutionOverflow','execution',None,None))
        f = 'func main(x: tf<2,2>) -> tf<2,2> { return x; }'
        for raw, expected in [('1.5','4/3'),('0.003','1/243'),('nan','nan'),('+inf','+inf'),('-inf','-inf')]:
            call(f,[raw],options=['--float-format','fraction'],stdout=f'{expected} : tf<2,2>\n')
        call(f,['36.1'],status=2,error=('ArgumentRange','construction',0,None))
        call(f,['1e0'],status=2,error=('ArgumentParse','construction',0,None))
        s = 'func main(x: string) -> string { return x; }'
        for text in ['', '--json-diagnostics', '--', 'e\u0301 😀', r'\n']:
            call(s,[text],stdout=f'{text} : string\n')
        c = 'func main(x: char) -> char { return x; }'
        call(c,['😀'],stdout='😀 : char\n')
        call(c,['e\u0301'],status=2,error=('ArgumentRange','construction',0,None))
        a = 'func main(x: [ti<12>]) -> ti<12> { var total: ti<12> = 0; for v in x { total += v; } return total; }'
        call(a,['[1,2,3]'],stdout='6 : ti<12>\n')
        call(a,['[]'],stdout='0 : ti<12>\n')
        call(a,['[1,2,3]'],options=['--max-cells','2'],status=2,error=('ArgumentLimit','construction',0,None))
        call(a,['[]'],options=['--max-allocations','0'],status=2,error=('ArgumentLimit','construction',0,None))
        af = 'func main(x: [tf<2,2>]) -> tf<2,2> { return x[0]; }'
        call(af,['[1.5,0.003]'],options=['--float-format','fraction'],stdout='4/3 : tf<2,2>\n')
        ac = 'func main(x: [char]) -> char { return x[0]; }'
        call(ac,[r'["\uD83D\uDE00"]'],stdout='😀 : char\n')
        call(ac,[r'["a","\uD800"]'],status=2,error=('ArgumentParse','construction',0,1))
        unused = 'func main(label: string, x: [ti<2>]) -> string { print(label); return label; }'
        call(unused,['hello','[1,5]'],status=2,error=('ArgumentRange','construction',1,1))
        call(unused,['hello','[1]'],options=['--max-input-text-scalars','4'],status=2,error=('ArgumentLimit','construction',0,None))
        trap = 'func main(a: ti<2>, b: ti<2>) -> ti<2> { print(a); return a + b; }'
        call(trap,['4','1'],status=1,stdout='4\n',error=('ExecutionOverflow','execution',None,None))
        call('func main() -> ti<2> { return 4; }',sep=False,stdout='4 : ti<2>\n')
        call('func @f(%x: ti<2>) -> ti<2> { entry: ret %x }',['-4'],tir=True,stdout='-4 : ti<2>\n')
    print(f'IO1D CLI smoke tests: {passed}/{passed} passed')


if __name__ == '__main__':
    main()
