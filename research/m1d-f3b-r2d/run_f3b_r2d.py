#!/usr/bin/env python3
"""Historical legacy executable comparison; run from TRIAD repository."""
import argparse, hashlib, json, os, pathlib, subprocess, tempfile, zipfile
P=pathlib.Path
p=argparse.ArgumentParser(); p.add_argument('--out',required=True,type=P); a=p.parse_args(); out=a.out.expanduser().resolve(); out.mkdir(parents=True,exist_ok=False)
def run(cmd,cwd):
    return subprocess.run([str(x) for x in cmd],cwd=cwd,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=600)
def git(*args):
    r=run(['git',*args],root); r.check_returncode(); return r.stdout.decode().strip()
root=P.cwd(); refs={'reference':'9c9a527','candidate':'7e1f8a9'}; refs={k:git('rev-parse',v+'^{commit}') for k,v in refs.items()}
(out/'metadata.json').write_text(json.dumps({'commits':refs,'dotnet':run(['dotnet','--info'],root).stdout.decode()},indent=2))
rows=[]; cases=[]
with tempfile.TemporaryDirectory(prefix='triad-r2d-') as tmp:
    tmp=P(tmp); trees={}
    for label,rev in refs.items():
        tree=tmp/label; tree.mkdir(); archive=tmp/(label+'.zip'); git('archive','--format=zip','-o',str(archive),rev)
        with zipfile.ZipFile(archive) as z: z.extractall(tree)
        trees[label]=tree
        r=run(['dotnet','build','tools/TernaryVm','-c','Release'],tree); (out/(label+'-build.log')).write_bytes(r.stdout); r.check_returncode()
    source=trees['reference']; inputs=out/'inputs'; inputs.mkdir()
    def add(path,opts=(),mode='compile',required=False):
        cases.append((path,opts,mode,required))
    for path in sorted((source/'examples').rglob('*')):
        if path.suffix in ('.triad','.tir') and 'modules' not in path.parts: add(path.relative_to(source).as_posix())
    for version in range(1,5): add('examples/ternary-vm/sum-countdown.asm',('--image-version',str(version)),'assemble',True)
    add('examples/ternary-vm/sum-countdown.asm',(), 'assemble',True)
    for name in ['sum-countdown.triad','float-thirds.triad','utf9t-print.triad','ownership-stress.triad','scalar-spill-reuse.tir']:
        add('examples/ternary-vm/'+name,required=True)
    for option in ['--managed-heap','--ownership-slots','--last-use-reclamation','--optimize-ownership','--move-ownership','--optimize-edges','--reuse-scalar-slots','--reuse-reference-slots','--compact-references','--compact-staging','--compact-text','--compact-buffer','--monitor-entry','--typed-entry']:
        for name in ['sum-countdown.triad','ownership-stress.triad','utf9t-print.triad']:
            add('examples/ternary-vm/'+name,(option,))
    for i,(path,opts,mode,required) in enumerate(cases):
        folder=out/f'case-{i:03d}'; folder.mkdir(); data=(source/path).read_bytes(); (folder/P(path).name).write_bytes(data)
        row={'case':i,'source':path,'options':opts,'mode':mode,'required':required,'source_sha256':hashlib.sha256(data).hexdigest()}
        blobs={}
        for label,tree in trees.items():
            target=folder/(label+'.tvm'); dll=tree/'tools/TernaryVm/bin/Release/net10.0/TernaryVm.dll'
            r=run(['dotnet',dll,mode,folder/P(path).name,'-o',target,*opts],tree); (folder/(label+'.log')).write_bytes(r.stdout)
            blob=target.read_bytes() if target.exists() else None; blobs[label]=blob
            row[label]={'exit':r.returncode,'sha256':hashlib.sha256(blob).hexdigest() if blob is not None else None,'header':blob.splitlines()[0].decode(errors='replace') if blob else None}
        x,y=blobs.values(); rc,cc=(row[k]['exit'] for k in refs)
        row['status']='MATCH' if rc==cc==0 and x is not None and x==y and row['reference']['header'] in [f'TRIADVM {v}' for v in range(1,5)] else 'BOTH_REJECTED' if rc==cc==2 and x is None and y is None and not required else 'FAIL'
        rows.append(row); print(i,path,opts,row['status'],flush=True)
        (out/'results.json').write_text(json.dumps(rows,indent=2))
counts={s:sum(r['status']==s for r in rows) for s in ['MATCH','BOTH_REJECTED','FAIL']}; (out/'summary.json').write_text(json.dumps(counts,indent=2)); print(counts)
with zipfile.ZipFile(str(out)+'.zip','w',zipfile.ZIP_DEFLATED) as z:
    for f in sorted(out.rglob('*')):
        if f.is_file(): z.write(f,f.relative_to(out))
raise SystemExit(1 if counts['FAIL'] or not counts['MATCH'] else 0)
