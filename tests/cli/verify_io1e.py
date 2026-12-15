#!/usr/bin/env python3
"""IO1E1: execute real VM and optional ARM64 AOT artifacts, emit REBEL/R2R only.
No external simulator execution is implied. Evidence goes into a new directory.
"""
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
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--out', type=Path, required=True)
    ap.add_argument('--arm64', action='store_true')
    ap.add_argument('--workbench-dll', type=Path)
    args = ap.parse_args()
    cli = ROOT / 'src/TRIAD.Cli/bin/Release/net10.0/triad.dll'
    vm = ROOT / 'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
    for path in (cli, vm):
        if not path.is_file():
            raise SystemExit(f'Build Release first: missing {path}')
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    log = out / 'commands.jsonl'
    counts = dict(vm=0, arm64=0, native_assembly=0, r2r_emission=0)

    def run(command, data=None, timeout=90):
        command = [str(x) for x in command]
        result = subprocess.run(command, input=data, capture_output=True,
                                encoding='utf-8', timeout=timeout)
        with log.open('a', encoding='utf-8') as f:
            f.write(json.dumps(dict(command=command, input=data, exit=result.returncode,
                                    stdout=result.stdout, stderr=result.stderr), ensure_ascii=False)+'\n')
        return result

    def ok(command, data=None, timeout=90):
        r = run(command, data, timeout)
        if r.returncode:
            raise AssertionError((command, r.returncode, r.stdout, r.stderr))
        return r

    def require(condition, detail):
        if not condition:
            raise AssertionError(detail)

    metadata = dict(dotnet=ok(['dotnet','--version']).stdout.strip(),
                    revision=ok(['git','-C',ROOT,'rev-parse','HEAD']).stdout.strip(),
                    checkout_status=ok(['git','-C',ROOT,'status','--short']).stdout,
                    cli_sha256=sha(cli), vm_cli_sha256=sha(vm))
    (out/'environment.json').write_text(json.dumps(metadata,indent=2)+'\n')
    add = out / 'add.triad'
    add.write_text('func main(a: ti<2>, b: ti<2>) -> ti<2> { return a + b; }\n')
    vmimage = out / 'add.tvm'
    ok(['dotnet', vm, 'compile', add, '-o', vmimage, '--monitor-entry'])
    fixed_vm = sha(vmimage)
    for a in range(-4, 5):
        for b in range(-4, 5):
            r = run(['dotnet', vm, 'run', vmimage], f'2\n{a}\n{b}\n')
            expected = a + b
            if abs(expected) > 4:
                require(r.returncode == 1 and 'TRAP ArithmeticOverflow' in r.stderr and not r.stdout, (a,b,r))
            else:
                require(r.returncode == 0 and re.search(rf'HALT result={expected} steps=',r.stderr) and not r.stdout, (a,b,r))
            require(sha(vmimage) == fixed_vm, 'VM image changed')
            counts['vm'] += 1
    for data,status in [('2\n5\n1\n',14),('2\n1\n-5\n',14),('1\n3\n',15),('2\nabc\n1\n',16),('2\n1\n',16)]:
        r=run(['dotnet',vm,'run',vmimage],data)
        require(r.returncode==1 and f'EXIT code={status} steps=' in r.stderr and not r.stdout, (data,r))
        require(sha(vmimage)==fixed_vm,'VM image changed')
        counts['vm']+=1
    for command,filename in [('emit-native','add.tas'),('emit-r2r','add.s')]:
        r=ok(['dotnet',cli,command,add,'--register-entry'])
        require('entry_range:' in r.stdout and 'entry_count:' in r.stdout, (command,r))
        (out/filename).write_text(r.stdout)
        if command=='emit-r2r': counts['r2r_emission']+=1
    if args.workbench_dll:
        wb=args.workbench_dll.resolve(strict=True)
        native=(out/'add.tas').read_text()
        r=ok(['dotnet',wb,'rebel6','asm','-'],native)
        words=r.stdout.splitlines()
        require(bool(words) and all(re.fullmatch(r'[-+0]{32}',w) for w in words),r.stdout)
        (out/'add.machine.trits').write_text(r.stdout)
        decoded=ok(['dotnet',wb,'rebel6','dis','-'],r.stdout).stdout
        require(ok(['dotnet',wb,'rebel6','asm','-'],decoded).stdout.splitlines()==words,'native round trip mismatch')
        counts['native_assembly']+=1
    if args.arm64:
        binary=out/'add-arm64'
        ok(['dotnet',cli,'build',add,'--target','MacOS_ARM64','--native-entry','-o',binary],timeout=360)
        fixed=sha(binary)
        require('arm64' in ok(['/usr/bin/file','-b',binary]).stdout,'not ARM64')
        for a,b,status,result in [('3','1',0,'4 : ti<2>\n'),('-4','4',0,'0 : ti<2>\n'),('3','2',1,''),('5','1',14,''),('abc','1',16,'')]:
            r=run([binary,a,b])
            require(r.returncode==status and r.stdout==result,(a,b,r))
            if status==14: require('ArgumentRange' in r.stderr,r)
            if status==16: require('ArgumentParse' in r.stderr,r)
            require(sha(binary)==fixed,'ARM64 artifact changed')
            counts['arm64']+=1
        r=run([binary,'3'])
        require(r.returncode==15 and 'ArgumentCount' in r.stderr and not r.stdout,r)
        counts['arm64']+=1
        # All supported entry spellings and arrays; print each value to verify it survives.
        mixed=out/'mixed.triad'
        mixed.write_text('''func main(t: trit, b: bool, n: ti<256>, f: tf<2,2>, d: float, c: char, s: string,
    digits: [trit], flags: [bool], integers: [ti<2>], small: [tf<2,2>], floats: [float], chars: [char], texts: [string]) -> ti<2> {
    print(t); print(b); print(n); print(f); print(d); print(c); print(s);
    print(digits); print(flags); print(integers); print(small); print(floats); print(chars); print(texts);
    var local: [ti<2>] = integers; local[0] = 4;
    return local[0] - integers[0];
}\n''',encoding='utf-8')
        mixedbin=out/'mixed-arm64'
        ok(['dotnet',cli,'build',mixed,'--target','MacOS_ARM64','--native-entry','-o',mixedbin],timeout=360)
        fixed=sha(mixedbin)
        tokens=['-1','true',str((3**256-1)//2),'1.5','0.003','😀','e\u0301 😀',
                '[-1,0,1]','[true,false]','[1,2]','[1.5,"nan"]','[2.75]','["λ","😀"]','["", "e\\u0301"]']
        for n in ('1','2'):
            tokens[9]=f'[{n},2]'
            reference=ok(['dotnet',cli,'run',mixed,'--',*tokens])
            actual=ok([mixedbin,*tokens])
            require(actual.stdout==reference.stdout and actual.stdout.endswith(f'{4-int(n)} : ti<2>\n'),(actual,reference))
            require(sha(mixedbin)==fixed,'mixed ARM64 artifact changed')
            counts['arm64']+=1
        tokens[13]='["ok","\\uD800"]'
        r=run([mixedbin,*tokens])
        require(r.returncode==16 and 'ArgumentParse' in r.stderr and not r.stdout,r)
        counts['arm64']+=1
        require(sha(mixedbin)==fixed,'mixed ARM64 artifact changed')
    summary=dict(counts=counts, vm_sha256=fixed_vm,
                 native_rebel_executed=False, r2r_executed=False,
                 arm64_requested=args.arm64,
                 sources={p.name:sha(p) for p in out.iterdir() if p.is_file() and p!=log})
    (out/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
    print(json.dumps(summary,indent=2))
    print('IO1E1: requested VM/ARM64 tests passed; REBEL-6 and R2R runtime execution NOT established.')


if __name__=='__main__':
    main()
