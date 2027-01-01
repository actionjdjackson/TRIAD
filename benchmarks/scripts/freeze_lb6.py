#!/usr/bin/env python3
"""Freeze/verify LB-6 and optionally integrate it into the existing LB-4 website.
Install beside lb6.py in benchmarks/scripts. Never modify historical LB-4 files.
"""
import argparse
import json
import subprocess
from pathlib import Path
import lb4, lb6
from suite import ROOT, REPO, FIELDS, VIEWS, cases, digest, matches, read_csv, require, save
from measure import strip
from compare import summarize

FOLDER = ROOT/'results/lb6-final'
LOCK = ROOT/'specifications/lb6.json'

# Decode the UTF-8 JSON file at p and return its contents.
def load(p):
    return json.loads(p.read_text(encoding='utf8'))

# Require the CSV at path to match rows after string conversion; reject drift.
def csv_equal(path, rows):
    require(read_csv(path)==[{k:str(v) for k,v in r.items()} for r in rows], f'CSV drift: {path}')

# Verify LB-6 wrapper-removal evidence against the locked LB-4 inputs and return integrity
# payload, ordered source data and ordered metrics.
def inspect():
    old_runs, old_rows = lb4.verify()
    require((len(old_runs),len(old_rows))==(282,564),'LB-4 coverage mismatch')
    env=load(FOLDER/'environment.json')
    require(env['study']=='LB-6' and env['base']=='LB-4' and env['track']=='A' and env['variant']=='wrapper removal only','Wrong study')
    require(not env['git_status'].strip(),'Run was not made from a clean checkout; commit runner and rerun in fresh directory')
    require(env['baseline_lock']==digest(lb4.LOCK) and env['baseline_metrics']==digest(lb4.RESULTS/'source-metrics.csv'),'Baseline drift')
    require(env['runner']==digest(Path(lb6.__file__)),'Runner drift')
    subprocess.run(['git','cat-file','-e',env['revision']+'^{commit}'],cwd=REPO,check=True)
    require(bool(env['assemblies']) and 'TRIAD.Compiler.dll' in env['assemblies'],'Missing assembly evidence')
    report=load(FOLDER/'verification.json'); streams=load(FOLDER/'tokens.json')
    require(report['study']=='LB-6' and report['track']=='A','Wrong verification report')
    manifest=cases(); runs=report['runs']; base={r['case_id']:r for r in old_runs if r['language']=='triad'}
    old={(r['case_id'],r['view']):r for r in old_rows if r['language']=='triad'}
    require(len(manifest)==len(runs)==len(base)==47 and len(old)==94,'Coverage mismatch')
    rows=[]; pairs=[]; paths=set(); sources={}; metrics={}; expected_files=set()
    for c,r in zip(manifest,runs):
        k=c['id']; a=ROOT/base[k]['path']; b=FOLDER/'sources'/(k+'.triad'); expected_files.add(b)
        ap=str(a.relative_to(ROOT)); bp=str(b.relative_to(ROOT)); paths.update((ap,bp))
        require(r['case_id']==k and r['original_path']==ap and r['path']==bp and r['original_sha256']==digest(a) and r['sha256']==digest(b),'Source identity mismatch '+k)
        x=a.read_text(encoding='utf8'); y=b.read_text(encoding='utf8')
        require(lb6.transform(x)==y and lb6.without_wrapper(streams[ap])==streams[bp],'Transformation mismatch '+k)
        require(r['status']=='pass' and r['tir_equal'] is True and r['tir_explicit_exit']==r['tir_implicit_exit']==0,'Incomplete equivalence '+k)
        require(r['explicit']==r['implicit'] and matches(c,'triad',r['implicit']['exit'],r['implicit']['stdout'],r['implicit']['stderr']),'Outcome mismatch '+k)
        lesson,index=k.split('/'); index=int(index)-1
        sources.setdefault(lesson,{})[index]=y; views=[]
        for view in VIEWS:
            require(view!='no_imports' or (strip(x)==x and strip(y)==y),'Unexpected imports '+k)
            oc=lb6.counts(x,streams[ap]); nc=lb6.counts(y,streams[bp]); require(all(oc[f]==int(old[k,view][f]) for f in FIELDS),'Baseline counts drift '+k)
            rows.append(dict(case_id=k,language='triad',path=bp,sha256=digest(b),view=view,**nc))
            pairs.append(dict(case_id=k,view=view,**{f+'_saved':oc[f]-nc[f] for f in FIELDS}))
            views.append([nc[f] for f in FIELDS])
        metrics.setdefault(lesson,{})[index]=views
    require(set(streams)==paths and set((FOLDER/'sources').rglob('*.triad'))==expected_files,'Extra sources or streams')
    combined=rows+[r for r in old_rows if r['language']!='triad']
    csv_equal(FOLDER/'source-metrics.csv',combined)
    csv_equal(FOLDER/'summary.csv',list(summarize(combined,lb4.LANGUAGES)))
    csv_equal(FOLDER/'entry-point-savings.csv',pairs)
    files={str(p.relative_to(FOLDER)):digest(p) for p in sorted(FOLDER.rglob('*')) if p.is_file()}
    payload=dict(study='LB-6',revision=env['revision'],baseline_lock=env['baseline_lock'],runner=env['runner'],files=files)
    # Convert mapping d of lesson/preset indices to ordered lists, requiring contiguous zero-
    # based indices.
    def ordered(d):
        require(all(set(v)==set(range(len(v))) for v in d.values()),'Noncontiguous preset index')
        return {k:[v[i] for i in range(len(v))] for k,v in d.items()}
    return payload,ordered(sources),ordered(metrics)

# Prepare scoped website changes from web, sources and metrics; write only when apply is
# requested.
def website(web,sources,metrics,apply):
    public=web.resolve()/'public'; html=public/'language.html'; js=public/'language.js'
    changes={}
    # Read path and replace each anchor pair exactly once, staging the resulting text in the
    # change mapping.
    def edit(path,pairs):
        s=path.read_text(encoding='utf8')
        for a,b in pairs:
            require(s.count(a)==1,f'{path}: expected one anchor {a!r}')
            s=s.replace(a,b,1)
        changes[path]=s
    edit(html,[('<div id="versions"','<label class="countOption"><input type="checkbox" id="implicitEntry"> Use implicit TRIAD entry points (LB-6)</label><p class="fine" id="entryStudy" aria-live="polite">LB-4 explicit entry-point baseline.</p><div id="versions"'),
               ('<script src="language.js"></script>','<script src="implicit-entry.js"></script><script src="language.js"></script>'),
               ('<details><summary>How the counts work</summary>','<p class="fine">LB-6 isolates removal of the TRIAD main wrapper: 47/47 paired execution contracts and recorded TIR outputs match. Comparator measurements are inherited from LB-4. <a href="lb6-summary.csv" download>LB-6 summary</a> · <a href="lb6-source-metrics.csv" download>LB-6 source metrics</a> · <a href="lb6-entry-point-savings.csv" download>Paired savings</a> · <a href="optional-entry-points.md" download>Language semantics</a>.</p><details><summary>How the counts work</summary>'),
               ('TRIAD, Rust and C++ include their main functions.','Rust and C++ include their main functions in these examples. TRIAD offers both entry-point forms.')])
    edit(js,[('const programs=l=>[l.cases,','const programs=l=>[q(\'#implicitEntry\').checked?l.cases.map((c,i)=>({...c,src:implicitEntrySources[l.slug][i]})):l.cases,'),
             (" return sourceMetrics[lesson.slug][index].map(pair=>pair[Number(q('#omit').checked)]);", " const view=Number(q('#omit').checked);\n const values=sourceMetrics[lesson.slug][index].map(pair=>pair[view]);\n if(q('#implicitEntry').checked)values[0]=implicitEntryMetrics[lesson.slug][index][view];\n return values;"),
             ("q('#toggleSize').onclick=()=>q('#omit').click();", "q('#toggleSize').onclick=()=>q('#omit').click();\nq('#implicitEntry').onchange=()=>{q('#entryStudy').textContent=q('#implicitEntry').checked?'LB-6 implicit entry points · 47/47 execution and TIR matches.':'LB-4 explicit entry-point baseline.';table();paint(currentLesson)};")])
    new={public/'implicit-entry.js':'const implicitEntrySources='+json.dumps(sources,ensure_ascii=True)+';\nconst implicitEntryMetrics='+json.dumps(metrics)+';\n'}
    for name in ('summary.csv','source-metrics.csv','entry-point-savings.csv'):
        new[public/('lb6-'+name)]=(FOLDER/name).read_text(encoding='utf8')
    new[public/'optional-entry-points.md']=(REPO/'docs/optional-entry-points.md').read_text(encoding='utf8')
    for p in new: require(not p.exists(),f'Refusing to overwrite {p}')
    changes.update(new)
    for p in changes: print(('Writing ' if apply else 'Would write ')+str(p))
    if apply:
        backups={p:p.read_bytes() if p.exists() else None for p in changes}
        try:
            for p,s in changes.items(): p.write_text(s,encoding='utf8')
        except Exception:
            for p,b in backups.items():
                if b is None: p.unlink(missing_ok=True)
                else: p.write_bytes(b)
            raise

# Parse freeze and website options, create or verify the integrity lock and optionally
# stage/apply website updates.
def main():
    p=argparse.ArgumentParser(description=__doc__); p.add_argument('--freeze',action='store_true'); p.add_argument('--website',type=Path); p.add_argument('--apply',action='store_true'); a=p.parse_args()
    payload,sources,metrics=inspect()
    if a.freeze and not LOCK.exists(): save(LOCK,payload)
    require(LOCK.exists(),'Use --freeze to create the first integrity lock')
    require(load(LOCK)==payload,'LB-6 integrity lock mismatch')
    print('LB-6 verified: 47/47 paired execution passes, 47/47 recorded identical TIR, 564 metric rows')
    if a.website: website(a.website,sources,metrics,a.apply)
    elif a.apply: p.error('--apply requires --website')

if __name__=='__main__': main()
