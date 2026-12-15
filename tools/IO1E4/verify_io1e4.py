#!/usr/bin/env python3
"""Supplemental IO1E4 probes. Run after the unchanged IO1E1 runner --arm64.
Expected outcomes are independent mathematical / protocol oracles, not interpreter output.
No compiler or simulator source changes; no fallback from native execution.
"""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import platform
import re
import subprocess
import sys


def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def vm_plan():
    cases = []
    def add(name, args, result=None, *, status=None, stdout='', data=None):
        if status is None:
            status = 0
        if data is None:
            data = '\n'.join([str(len(args)), *map(str,args)])+'\n'
        cases.append(dict(program=name, inputs=args, data=data, result=result,
                          status=status, stdout=stdout))
    for a in range(-4,5):
        for b in range(-4,5):
            add('cmp',[a,b],(a>b)-(a<b))
    for s in (-1,0,1):
        for x in range(-4,5):
            n = x+s if s else 0
            add('lazy',[s,x],n if abs(n)<=4 else None,
                status=0 if abs(n)<=4 else 'overflow')
    for a in range(-4,5):
        add('neg',[a],-a)
    for s in (-1,0,1):
        for b in (0,1):
            add('domains',[s,b],s)
    for args in ([2,0],[-2,1],[0,-1],[1,2]):
        add('domains',args,status=14)
    for args in ([9,2,4,1],[2,9,1,4],[1,2,3,4],[-2,4,-5,1],
                 [265720,0,0,0],[-265720,0,0,0],[265720,-1,0,0],
                 [-265720,1,0,0],[265720,0,1,0]):
        a,b,c,d=args
        n=(a-b)+(c-d)
        valid=all(abs(v)<=265720 for v in (a-b,c-d,n))
        add('four',args,n if valid else None,status=0 if valid else 'overflow')
    add('four',[0,0,0,265721],status=14)
    add('four',[1,2,3],status=15)
    add('trace',[3,1],4,stdout='3\n')
    add('trace',[4,1],status='overflow',stdout='4\n')
    add('trace',[1,5],status=14)
    add('trace',[1],status=15)
    add('trace',[],status=16,data='2\n1\n')
    add('trace',[],status=16,data='2\n1\nabc\n')
    add('trace',[],status=16,data='2\n1\n9999999999999999999999999\n')
    add('trace',[],status=16,data='')
    return cases


VM_SOURCES={
    'cmp':'func main(a: ti<2>, b: ti<2>) -> trit { return a <=> b; }',
    'lazy':'func main(s: trit, start: ti<2>) -> ti<2> { return s : start - 1 : 0 : start + 1; }',
    'neg':'func main(a: ti<2>) -> ti<2> { return -a; }',
    'domains':'func main(s: trit, flag: bool) -> trit { return s; }',
    'four':'func main(a: ti<12>, b: ti<12>, c: ti<12>, d: ti<12>) -> ti<12> { return (a-b)+(c-d); }',
    'trace':'func main(a: ti<2>, b: ti<2>) -> ti<2> { print(a); return a+b; }',
}


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root',type=Path,default=Path.cwd())
    ap.add_argument('--base',type=Path,required=True,help='completed verify_io1e.py --arm64 output directory')
    ap.add_argument('--out',type=Path,required=True,help='new evidence directory')
    args=ap.parse_args()
    root=args.root.resolve(strict=True)
    base=args.base.resolve(strict=True)
    out=args.out.resolve()
    cli=root/'src/TRIAD.Cli/bin/Release/net10.0/triad.dll'
    vm=root/'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
    for path in (cli,vm):
        if not path.is_file(): raise SystemExit(f'Missing Release build: {path}')
    if platform.system()!='Darwin':
        raise SystemExit('ARM64 NativeAOT verification requires macOS. The .NET host must be ARM64; Python may run under Rosetta.')
    baseline=json.loads((base/'summary.json').read_text())
    env=json.loads((base/'environment.json').read_text())
    if baseline['counts']['vm']!=86 or baseline['counts']['arm64']!=9 or not baseline['arm64_requested']:
        raise SystemExit('Baseline must contain all 86 VM and 9 ARM64 cases.')
    if env['cli_sha256']!=sha(cli) or env['vm_cli_sha256']!=sha(vm):
        raise SystemExit('Release CLI hashes changed since baseline; rebuild/retest in a fresh baseline directory.')
    for name,h in baseline['sources'].items():
        if Path(name).name!=name or not (base/name).is_file() or sha(base/name)!=h:
            raise SystemExit(f'Baseline artifact missing or changed: {name}')
    out.mkdir(parents=True,exist_ok=False)
    isolated=out/'invocation-cwd'; isolated.mkdir()
    commands=out/'commands.jsonl'; results=out/'cases.jsonl'
    counts=Counter(); passed=Counter(); artifacts={}
    failures=[]

    def record(path,obj):
        with path.open('a',encoding='utf-8') as f: f.write(json.dumps(obj,ensure_ascii=False)+'\n')

    def run(cmd,data=None,timeout=90):
        command=list(map(str,cmd))
        try:
            r=subprocess.run(command,input=data,capture_output=True,encoding='utf-8',timeout=timeout,cwd=isolated)
        except (OSError,subprocess.TimeoutExpired) as e:
            record(commands,dict(command=command,input=data,error=str(e)))
            raise
        record(commands,dict(command=command,input=data,exit=r.returncode,stdout=r.stdout,stderr=r.stderr))
        return r

    def ok(cmd,timeout=90):
        r=run(cmd,timeout=timeout)
        if r.returncode!=0: raise RuntimeError(f'Command failed: {cmd}\n{r.stdout}\n{r.stderr}')
        return r

    def probe(target,name,cmd,expected_exit,expected_stdout,stderr_pattern=None,data=None,artifact=None):
        r=run(cmd,data)
        same=artifact is None or sha(artifact)==artifacts[str(artifact)]
        matches=r.returncode==expected_exit and r.stdout==expected_stdout and same
        if stderr_pattern is None: matches=matches and not r.stderr
        else: matches=matches and bool(re.search(stderr_pattern,r.stderr))
        rec=dict(target=target,program=name,command=list(map(str,cmd)),input=data,
                 expected_exit=expected_exit,expected_stdout=expected_stdout,expected_stderr_pattern=stderr_pattern,
                 actual_exit=r.returncode,actual_stdout=r.stdout,actual_stderr=r.stderr,
                 artifact_sha256=sha(artifact) if artifact else None,artifact_unchanged=same,passed=matches)
        record(results,rec); counts[target]+=1
        if matches: passed[target]+=1
        else:
            failures.append(rec)
            print(f'FAIL {target}/{name}: {r.returncode} {r.stdout!r} {r.stderr!r}',file=sys.stderr,flush=True)

    def freeze(path):
        artifacts[str(path)]=sha(path)
        return path

    def source(name,text):
        p=out/(name+'.triad'); p.write_text(text+'\n',encoding='utf-8'); return p

    metadata=dict(platform=platform.platform(),machine=platform.machine(),python=sys.version,
                  dotnet=ok(['dotnet','--info']).stdout,revision=ok(['git','-C',root,'rev-parse','HEAD']).stdout.strip(),
                  checkout_status=ok(['git','-C',root,'status','--short']).stdout,
                  cli_sha256=sha(cli),vm_cli_sha256=sha(vm),baseline_summary_sha256=sha(base/'summary.json'),
                  runner_sha256=sha(Path(__file__).resolve()))
    (out/'environment.json').write_text(json.dumps(metadata,indent=2)+'\n')
    images={}
    for name,text in VM_SOURCES.items():
        p=source('vm-'+name,text); image=out/('vm-'+name+'.tvm')
        ok(['dotnet',vm,'compile',p,'-o',image,'--monitor-entry']); images[name]=freeze(image)
    for c in vm_plan():
        status=c['status']; artifact=images[c['program']]
        pattern=(rf'(?m)^HALT result={c["result"]} steps=\d+$' if status==0 else
                 r'(?m)^TRAP ArithmeticOverflow at pc=\d+$' if status=='overflow' else
                 rf'(?m)^EXIT code={status} steps=\d+$')
        probe('vm',c['program'],['dotnet',vm,'run',artifact],0 if status==0 else 1,c['stdout'],pattern,c['data'],artifact)
    # Capability rejection must fail at compile time, without producing an image.
    for name,signature in [('wide','x: ti<13>'),('float','x: float'),('text','x: string'),('array','x: [trit]'),
                           ('arity','a: trit, b: trit, c: trit, d: trit, e: trit')]:
        p=source('unsupported-'+name,f'func main({signature}) -> void {{ return; }}')
        dest=out/('unsupported-'+name+'.tvm')
        probe('vm_rejection',name,['dotnet',vm,'compile',p,'-o',dest,'--monitor-entry'],2,'','UnsupportedEntryTarget')
        if dest.exists(): raise AssertionError(f'Unsupported target emitted an image: {dest}')
    print(f'VM semantic probes: {passed["vm"]}/{counts["vm"]}; capability rejection: {passed["vm_rejection"]}/{counts["vm_rejection"]}',flush=True)

    def arm_check(binary):
        description=ok(['/usr/bin/file','-b',binary]).stdout
        if 'Mach-O' not in description or 'arm64' not in description or 'executable' not in description:
            raise AssertionError(f'Not a native ARM64 Mach-O executable: {description}')
        return freeze(binary)

    def build(name,text,options=()):
        p=source('arm-'+name,text); binary=out/('arm-'+name)
        ok(['dotnet',cli,'build',p,'--target','MacOS_ARM64','--native-entry',*options,'-o',binary],timeout=360)
        return arm_check(binary)

    def arm(name,binary,tokens,status,stdout,error=None):
        probe('arm64',name,[binary,*map(str,tokens)],status,stdout,error,artifact=binary)

    binary=arm_check(base/'add-arm64')
    for a in range(-4,5):
        for b in range(-4,5):
            n=a+b
            arm('add',binary,[a,b],0 if abs(n)<=4 else 1,
                f'{n} : ti<2>\n' if abs(n)<=4 else '',None if abs(n)<=4 else r'\(status 1\)')
    for tokens,status,error in [([5,1],14,'ArgumentRange'),([1,-5],14,'ArgumentRange'),([1],15,'ArgumentCount'),
                                ([1,2,3],15,'ArgumentCount'),(['abc',1],16,'ArgumentParse')]:
        arm('add',binary,tokens,status,'',error)
    f=build('float-text','func main(x: tf<2,2>, label: string, symbol: char) -> tf<2,2> { print(label); print(symbol); return x; }')
    # tf<2,2> display precision is two significant decimal digits. The expected
    # rationals are 4/3, 1/243, 3, -3, 36, and zero; special values are explicit.
    for raw,display,label,char in [('1.5','1.3','e\u0301','😀'),('0.003','0.0041','λ','A'),
                                   ('2.5','3','--','λ'),('-2.5','-3','','Z'),('36','36','max','界'),
                                   ('0.001','0','zero','0'),('nan','nan','NaN','N'),('+inf','+inf','positive','+'),
                                   ('-inf','-inf','negative','-')]:
        arm('float-text',f,[raw,label,char],0,f'{label}\n{char}\n{display} : tf<2,2>\n')
    for tokens,status,error in [(['36.1','hidden','A'],14,'ArgumentRange'),(['1e0','hidden','A'],16,'ArgumentParse'),
                                (['1.5','hidden','e\u0301'],14,'ArgumentRange'),(['1.5','hidden'],15,'ArgumentCount')]:
        arm('float-text',f,tokens,status,'',error)
    arr=build('array-count','func main(label: string, x: [ti<12>]) -> ti<40> { print(label); return x.count; }',
              ['--max-cells','3','--max-allocations','1'])
    for token,n in [('[]',0),('[1]',1),('[1,2,3]',3),('[-265720,265720]',2)]:
        arm('array-count',arr,['valid',token],0,f'valid\n{n} : ti<40>\n')
    for token,status,error in [('[1,2,3,4]',17,'ArgumentLimit'),('[1,265721]',14,'ArgumentRange'),
                               ('[1,"x"]',17,'ArgumentType'),('[1,]',16,'ArgumentParse'),('null',17,'ArgumentType')]:
        arm('array-count',arr,['hidden',token],status,'',error)
    all_unchanged=all(sha(Path(p))==h for p,h in artifacts.items())
    summary=dict(mode='IO1E4-supplemental',counts=dict(counts),passed=dict(passed),
                 total=sum(counts.values()),total_passed=sum(passed.values()),
                 baseline_counts=baseline['counts'],artifact_sha256=artifacts,artifacts_unchanged=all_unchanged,
                 failures=len(failures),machine_code_rebel6_executed=False,physical_ternary_hardware_executed=False)
    (out/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')
    print(json.dumps(summary,indent=2))
    if failures or not all_unchanged: raise SystemExit(1)


if __name__=='__main__': main()
