#!/usr/bin/env python3
"""Build comparators and run the unmodified TB3A protocol. Never publish rankings."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
REPO = ROOT.parents[1]
TB3A = ROOT / 'TB3A' / 'run_tb3a.py'
LANGS = ('cpp','rust','swift','julia','python')
FILES = {'cpp': ('contracts.hpp','adapter.cpp'), 'rust': ('contracts.rs','main.rs'),
         'swift': ('contracts.swift','main.swift'), 'julia': ('contracts.jl','adapter.jl'),
         'python': ('contracts.py','adapter.py')}
TOOLS = {'cpp': ('CXX','clang++'), 'rust': ('RUSTC','rustc'), 'swift': ('SWIFTC','swiftc'),
         'julia': ('JULIA','julia'), 'python': ('PYTHON',sys.executable)}
JULIA_FLAGS = ['--startup-file=no','--history-file=no','--color=no','--threads=1']


def sha(p): return hashlib.sha256(Path(p).read_bytes()).hexdigest()


def save(p, data):
    with p.open('x', encoding='utf8') as f:
        json.dump(data, f, indent=2, ensure_ascii=False, allow_nan=False)
        f.write('\n')


def run(cmd, timeout=180):
    cmd = list(map(str, cmd))
    try:
        p = subprocess.run(cmd, cwd=REPO, capture_output=True, text=True, encoding='utf8', timeout=timeout)
        return dict(command=cmd, exit=p.returncode, stdout=p.stdout, stderr=p.stderr)
    except (OSError, subprocess.TimeoutExpired, UnicodeError) as e:
        return dict(command=cmd, exit=None, stdout='', stderr=str(e))


def sources(lang):
    return [HERE/'implementations'/lang/name for name in FILES[lang]]


def plan(lang, exe, binary):
    a,b = sources(lang)
    if lang=='cpp':
        build=[exe,'-std=c++20','-O0','-Wall','-Wextra','-pedantic',b,'-o',binary]
    elif lang=='rust':
        build=[exe,'--edition=2021','-C','overflow-checks=yes','-C','opt-level=0',b,'-o',binary]
    elif lang=='swift':
        build=[exe,'-swift-version','6','-Onone',a,b,'-o',binary]
    elif lang=='julia': return None,[exe,*JULIA_FLAGS,b]
    elif lang=='python': return None,[exe,'-B',b]
    else: raise ValueError(lang)
    return build,[binary]


def tool(lang):
    var, default=TOOLS[lang]
    return shutil.which(os.environ.get(var, default))


def verify_inputs():
    p=run([sys.executable,'-B',TB3A,'--oracle-only'])
    if p['exit']!=0: raise RuntimeError(p['stdout']+p['stderr'])
    print(p['stdout'].strip(),flush=True)
    p=run([sys.executable,'-B',TB3A,'--verify-run',ROOT/'results/tb3a-triad-r1'])
    if p['exit']!=0: raise RuntimeError(p['stdout']+p['stderr'])
    print(p['stdout'].strip(),flush=True)


def one(lang, out, jobs):
    meta=out/(lang+'-build.json')
    exe=tool(lang)
    src=sources(lang)
    info=dict(language=lang, sources={str(p.relative_to(HERE)):sha(p) for p in src},
              tb3a_lock_sha256=sha(ROOT/'TB3A/tb3a-lock.json'), status='blocked')
    if exe is None:
        info['reason']='toolchain not found: '+TOOLS[lang][0]
        save(meta,info); return dict(status='blocked',passed=0,total=178,reason=info['reason'])
    version=run([exe,'-Vv' if lang=='rust' else '--version'])
    info.update(tool=exe,version=version)
    if version['exit']!=0:
        save(meta,info); return dict(status='blocked',passed=0,total=178,reason='version check failed')
    with tempfile.TemporaryDirectory(prefix='tb3b-'+lang+'-') as tmp:
        binary=Path(tmp)/'adapter'
        build,prefix=plan(lang,exe,binary)
        info['build']=run(build) if build else None
        if build and info['build']['exit']!=0:
            info['reason']='build failed'; save(meta,info)
            return dict(status='blocked',passed=0,total=178,reason=info['reason'])
        info['artifact_sha256']=sha(binary) if build else None
        info['command_prefix']=list(map(str,prefix)); info['status']='ready'; save(meta,info)
        command=[sys.executable,'-B',TB3A,'--adapter',lang,'--command-json',json.dumps(info['command_prefix']),
                 '--toolchain',json.dumps(dict(version=version,build_flags=list(map(str,build or prefix)))),
                 '--out',out/lang,'--jobs',str(jobs)]
        for p in src: command.extend(['--source',p])
        p=run(command,timeout=18000); save(out/(lang+'-runner.json'),p)
        print(p['stdout'],end='',flush=True)
        if p['stderr']: print(p['stderr'],file=sys.stderr,flush=True)
        if not (out/lang/'summary.json').is_file():
            return dict(status='blocked',passed=0,total=178,reason='runner produced no complete summary')
        s=json.loads((out/lang/'summary.json').read_text())
        check=run([sys.executable,'-B',TB3A,'--verify-run',out/lang]); save(out/(lang+'-archive-check.json'),check)
        passed=s['passed']; total=s['total']
        return dict(status='pass' if p['exit']==0 and check['exit']==0 and passed==total==178 else 'fail',passed=passed,total=total)


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--out',required=True,type=Path)
    ap.add_argument('--languages',nargs='+',choices=LANGS,default=list(LANGS))
    ap.add_argument('--jobs',type=int,default=1)
    args=ap.parse_args()
    if len(args.languages)!=len(set(args.languages)) or not 1<=args.jobs<=8: ap.error('unique languages; jobs 1..8')
    verify_inputs(); out=args.out.resolve(); out.mkdir(parents=True,exist_ok=False)
    results={}
    for lang in args.languages:
        print('\n=== '+lang+' ===',flush=True)
        results[lang]=one(lang,out,args.jobs)
        print(lang,results[lang],flush=True)
    report=dict(study='TB-3B',languages=results,passed=sum(v['passed'] for v in results.values()),
                planned=sum(v['total'] for v in results.values()),
                publication_gate='pending TB-3C negative controls, full static capability review and source accounting')
    save(out/'summary.json',report)
    print(json.dumps(report,indent=2),flush=True)
    return int(any(v['status']!='pass' for v in results.values()))

if __name__=='__main__':
    try: sys.exit(main())
    except (OSError,ValueError,RuntimeError) as e: sys.exit('TB3B: '+str(e))
