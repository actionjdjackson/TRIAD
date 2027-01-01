"""LB-6: optional-entry-point sensitivity study; install in benchmarks/scripts."""
import argparse
import json
import platform
import re
import subprocess
import sys
import textwrap
from pathlib import Path

import lb4
from lb3 import write_csv
from compare import summarize
from measure import strip, triad_tokens
from suite import ROOT, REPO, CLI, FIELDS, VIEWS, cases, digest, matches, require, save

HEADER = re.compile(r'^func main\(\) -> ([^\n{}]+) \{[ \t]*$', re.M)


# Remove the canonical main wrapper from text, dedent its body and return source with other
# declarations preserved.
def transform(text):
    """Remove only the canonical main wrapper, preserving all other declarations."""
    heads = list(HEADER.finditer(text))
    require(len(heads) == 1, 'Expected exactly one canonical main header')
    h = heads[0]
    require(text[h.end():].startswith('\n'), 'Expected multiline main')
    tail = text[h.end()+1:]
    # Canonical formatting puts the outer closing brace at column zero.
    end = re.search(r'^\}[ \t]*(?:\n|$)', tail, re.M)
    require(end is not None, 'Cannot locate canonical main closing brace')
    body = tail[:end.start()]
    require(body.strip(), 'Empty main body')
    return text[:h.start()] + textwrap.dedent(body) + tail[end.end():]


# Remove the corresponding main wrapper from tokens, matching balanced braces; return the
# remaining token sequence.
def without_wrapper(tokens):
    starts = [i for i in range(len(tokens)-4)
              if tokens[i:i+5] == ['func','main','(',')','->']]
    require(len(starts)==1, 'Unexpected main token sequence')
    start = starts[0]
    opening = tokens.index('{', start+5)
    depth = 0
    for i in range(opening, len(tokens)):
        if tokens[i]=='{': depth += 1
        elif tokens[i]=='}':
            depth -= 1
            if depth==0:
                return tokens[:start]+tokens[opening+1:i]+tokens[i+1:]
    raise ValueError('Unbalanced main body')


# Invoke the TRIAD CLI verb on path and return exit code, stdout and stderr without interpreting
# success.
def run(path, verb='run'):
    p = subprocess.run(['dotnet', str(CLI), verb, str(path)], cwd=ROOT,
                       capture_output=True, text=True, encoding='utf8', timeout=60)
    return dict(exit=p.returncode, stdout=p.stdout, stderr=p.stderr)


# Require token coverage of text and return nonempty-line, character, non-whitespace and token
# counts.
def counts(text, tokens):
    require(''.join(''.join(tokens).split())==''.join(text.split()), 'Lexer coverage mismatch')
    return dict(lines=sum(bool(l.strip()) for l in text.splitlines()),
                characters=len(text.replace('\n','')),
                non_whitespace_characters=len(''.join(text.split())), tokens=len(tokens))


# Verify the prior snapshot, test source wrapper removal and compare outcomes/tokens, writing
# new study evidence to out and returning exit status.
def study(out):
    old_runs, old_rows = lb4.verify()
    require(CLI.is_file(), 'Build TRIAD.Cli in Release first')
    require(len(old_runs)==282 and len(old_rows)==564, 'Unexpected LB-4 coverage')
    base = {r['case_id']:r for r in old_runs if r['language']=='triad'}
    previous = {(r['case_id'],r['view']):r for r in old_rows if r['language']=='triad'}
    require(len(base)==47 and len(previous)==94, 'Unexpected TRIAD coverage')
    out = out.resolve()
    require(out.is_relative_to(ROOT.resolve()/'results'), 'Use a fresh directory under benchmarks/results')
    out.mkdir(parents=True, exist_ok=False)
    env = dict(study='LB-6',base='LB-4',track='A',variant='wrapper removal only',
               python=sys.version, platform=platform.platform(),
               revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=REPO,text=True).strip(),
               git_status=subprocess.check_output(['git','status','--short'],cwd=REPO,text=True),
               dotnet=subprocess.check_output(['dotnet','--version'],text=True).strip(),
               assemblies={p.name:digest(p) for p in sorted(CLI.parent.glob('*.dll'))},
               baseline_lock=digest(lb4.LOCK), baseline_metrics=digest(lb4.RESULTS/'source-metrics.csv'),
               runner=digest(Path(__file__)))
    save(out/'environment.json',env)
    work=[]; report=[]
    for case in cases():
        key=case['id']; original=ROOT/base[key]['path']; new=out/'sources'/(key+'.triad')
        row=dict(case_id=key, original_path=base[key]['path'], original_sha256=digest(original))
        try:
            new.parent.mkdir(parents=True,exist_ok=True)
            new.write_text(transform(original.read_text(encoding='utf8')),encoding='utf8')
            row.update(path=str(new.relative_to(ROOT)),sha256=digest(new))
            work.append((case,original,new,row))
        except (ValueError,OSError) as e:
            row.update(status='fail',reason=str(e))
        report.append(row)
    paths=[str(p.relative_to(ROOT)) for _,a,b,_ in work for p in (a,b)]
    streams=triad_tokens(paths) if paths else {}
    save(out/'tokens.json',streams)
    rows=[]
    for case,original,new,row in work:
        key=case['id']; a=row['original_path']; b=row['path']
        try:
            original_tokens=streams[a]; new_tokens=streams[b]
            require(without_wrapper(original_tokens)==new_tokens,'Token change beyond main wrapper')
            x=run(original); y=run(new)
            row.update(explicit=x,implicit=y)
            require(matches(case,'triad',x['exit'],x['stdout'],x['stderr']), 'Current explicit program differs from LB-4 contract')
            require(matches(case,'triad',y['exit'],y['stdout'],y['stderr']), 'Implicit program differs from LB-4 contract')
            require(x==y,'Explicit and implicit observations differ')
            # TIR equality is supplementary evidence, not a source-size eligibility rule.
            tx=run(original,'emit-tir'); ty=run(new,'emit-tir')
            row['tir_equal']=tx['exit']==ty['exit']==0 and tx['stdout']==ty['stdout'] and not tx['stderr'] and not ty['stderr']
            row['tir_explicit_exit']=tx['exit']; row['tir_implicit_exit']=ty['exit']
            measured=[]
            for view in VIEWS:
                s=original.read_text(encoding='utf8'); t=new.read_text(encoding='utf8')
                if view=='no_imports':
                    require(strip(s)==s and strip(t)==t,'Import-adjusted TRIAD tokenization requires a separate adapter pass')
                oc=counts(s,original_tokens); nc=counts(t,new_tokens)
                require(all(oc[f]==int(previous[key,view][f]) for f in FIELDS),'Current lexer/count differs from archived baseline')
                measured.append(dict(case_id=key,language='triad',path=b,sha256=row['sha256'],view=view,**nc))
            rows.extend(measured); row['status']='pass'
        except (ValueError,KeyError,OSError,subprocess.TimeoutExpired) as e:
            row.update(status='fail',reason=str(e))
        print(key,row['status'],row.get('reason',''),flush=True)
    save(out/'verification.json',dict(study='LB-6',track='A',runs=report))
    passed=sum(r.get('status')=='pass' for r in report)
    print(f'{passed}/47 paired TRIAD programs passed; {sum(r.get("tir_equal",False) for r in report)}/47 identical TIR outputs')
    if passed!=47:
        print('Incomplete coverage; no aggregate comparison published. See verification.json.')
        return 1
    combined=rows+[r for r in old_rows if r['language']!='triad']
    require(len(combined)==564,'Measurement inventory mismatch')
    write_csv(out/'source-metrics.csv',combined)
    summary=list(summarize(combined,lb4.LANGUAGES))
    write_csv(out/'summary.csv',summary)
    pairs=[]
    for r in rows:
        old=previous[r['case_id'],r['view']]
        pairs.append(dict(case_id=r['case_id'],view=r['view'],**{f+'_saved':int(old[f])-r[f] for f in FIELDS}))
    write_csv(out/'entry-point-savings.csv',pairs)
    print('Full-source TRIAD totals:')
    for f in FIELDS:
        before=sum(int(r[f]) for r in old_rows if r['language']=='triad' and r['view']=='full')
        after=sum(r[f] for r in rows if r['view']=='full')
        print(f'{f}: {before} -> {after} ({before-after} saved)')
    print('Lesson-balanced non-whitespace ratios:')
    for r in summary:
        if r['view']=='full' and r['measure']=='non_whitespace_characters':
            print(r['comparator'],round(r['lesson_balanced_ratio'],6))
    return 0


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--out',type=Path,required=True)
    sys.exit(study(p.parse_args().out))
