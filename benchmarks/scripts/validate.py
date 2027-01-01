"""Compile and run all available Track A programs in a new evidence directory."""
import argparse
import concurrent.futures
import platform
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path
from suite import CLI, ROOT, SPEC, MANIFEST, cases, digest, inventory, matches, save

FLAGS = {'cpp':['-std=c++20','-O0'], 'rust':['--edition=2021','-C','overflow-checks=yes','-C','opt-level=0']}


# Run cmd in folder with timeout and captured UTF-8 streams; return CompletedProcess.
def execute(cmd, folder, timeout=60):
    return subprocess.run(cmd, cwd=folder, capture_output=True, text=True, encoding='utf8', timeout=timeout)


# Compile or execute source item for case in a temporary directory; return pass/fail/blocked row
# with diagnostics and output.
def validate(item, case):
    row = dict(item, status='blocked', build_status=None)
    lang = item['language']
    try:
        with tempfile.TemporaryDirectory() as td:
            source = ROOT / item['path']
            exe = str(Path(td)/'program')
            if lang in FLAGS:
                compiler = ['clang++'] if lang == 'cpp' else ['rustc','--crate-name','sample']
                build = execute([*compiler,*FLAGS[lang],str(source),'-o',exe],td)
                row.update(build_status=build.returncode,diagnostics=build.stderr.replace(str(ROOT)+'/', ''))
                if build.returncode:
                    return dict(row,status='fail',phase='build')
                cmd = [exe]
            elif lang == 'python':
                cmd = [sys.executable,'-I','-B',str(source)]
            else:
                cmd = ['dotnet',str(CLI),'run',str(source)]
            result = execute(cmd,td,15)
            out, err = result.stdout, result.stderr.replace(str(ROOT)+'/', '')
            ok = matches(case,lang,result.returncode,out,err)
            row.update(status='pass' if ok else 'fail',phase='run',build_status=0,
                       exit=result.returncode,stdout=out,stderr=err)
    except (OSError,subprocess.TimeoutExpired) as e:
        row['reason'] = str(e)
    return row


# Parse fresh output path and worker count, validate all source identities, capture toolchain
# provenance and run evidence, and return nonzero if a case fails or is blocked.
def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--out',type=Path,required=True)
    p.add_argument('--jobs',type=int,default=3)
    args = p.parse_args()
    items = inventory()
    lookup = {c['id']:c for c in cases()}
    folder = args.out.resolve()
    folder.mkdir(parents=True,exist_ok=False)
    env = dict(os=platform.platform(),python=platform.python_version(),flags=FLAGS)
    for tool, flag in [('rustc','-Vv'), ('clang++','--version'), ('dotnet','--version')]:
        env[tool] = execute([tool,flag],folder).stdout.strip() if shutil.which(tool) else None
    env['assemblies'] = {f.name:digest(f) for f in CLI.parent.glob('*.dll')}
    save(folder/'environment.json',env)
    with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
        rows = list(pool.map(lambda x: validate(x,lookup[x['case_id']]),items))
    save(folder/'verification.json',dict(version=SPEC['version'],track='A',
         manifest_sha256=digest(MANIFEST),runs=rows))
    failed = [r for r in rows if r['status']!='pass']
    print(len(rows)-len(failed),'of',len(rows),'passed')
    for row in failed:
        print(row['path'],row['status'])
    return int(bool(failed))


if __name__ == '__main__':
    sys.exit(main())
