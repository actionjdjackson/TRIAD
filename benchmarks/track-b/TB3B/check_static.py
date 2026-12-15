#!/usr/bin/env python3
"""Separate B-S capability probes; no runtime failure counts as a static pass."""
import argparse
import json
from pathlib import Path
import re
import sys
import tempfile
from run_tb3b import HERE, ROOT, LANGS, run, tool, sources, save, verify_inputs, sha

# Three exact nominal API mappings. Width-one integer isn't a comparator
# pilot type; its two probes remain unsupported, not inferred passes.
EXPRS={
 'cpp': [('Ti2(1) + Ti2(0)', 'Trit(1) + Ti2(0)'),
         ('choose(Trit(1),Ti2(0),[](std::string){})','choose(true,Ti2(0),[](std::string){})'),
         ('standard(Trit(1),Trit(0))','standard(true,Trit(0))')],
 'swift': [('try Ti2(1) + Ti2(0)','try Trit(1) + Ti2(0)'),
           ('try choose(Trit(1),Ti2(0),{_ in})','try choose(true,Ti2(0),{_ in})'),
           ('try standard(Trit(1),Trit(0))','try standard(true,Trit(0))')],
 'rust': [('Ti2::checked_add(Ti2::new(1).unwrap(),Ti2::new(0).unwrap())','Ti2::checked_add(Trit::new(1).unwrap(),Ti2::new(0).unwrap())'),
          ('choose(Trit::new(1).unwrap(),Ti2::new(0).unwrap(), |_| {})','choose(true,Ti2::new(0).unwrap(), |_| {})'),
          ('standard(Trit::new(1).unwrap(),Trit::new(0).unwrap())','standard(true,Trit::new(0).unwrap())')]
}
IDS=['nominal-01','nominal-02','nominal-04']
PATTERNS={'cpp':r'(?i)(invalid operands|no match for|no viable conversion|could not convert|no matching function|cannot convert)',
          'swift':r'(?i)(cannot convert value of type|binary operator .*cannot be applied|cannot apply binary operator)',
          'rust':r'(?i)(mismatched types|expected .*, found)'}


def compile_probe(lang,exe,expr,folder,name):
    src=sources(lang)[0]
    if lang=='cpp':
        path=folder/(name+'.cpp'); text='#include "contracts.hpp"\nint main() { (void)('+expr+'); }\n'
        cmd=[exe,'-std=c++20','-I',src.parent,'-fsyntax-only',path]
    elif lang=='swift':
        path=folder/(name+'.swift'); text='func probe() throws { _ = '+expr+' }\n'
        cmd=[exe,'-swift-version','6','-typecheck',src,path]
    else:
        path=folder/(name+'.rs'); text='#[path = '+json.dumps(str(src))+']\nmod contracts;\nuse contracts::*;\nfn main() { let _ = '+expr+'; }\n'
        cmd=[exe,'--edition=2021','--crate-name','static_probe','--emit=metadata',path,'-o',folder/(name+'.rmeta')]
    path.write_text(text,encoding='utf8')
    return dict(source=text,sha256=sha(path),result=run(cmd))


def assess(lang,probes):
    exe=tool(lang); results=[]
    with tempfile.TemporaryDirectory(prefix='tb3b-static-') as tmp:
        for p in probes:
            ident=p['id']; row=dict(id=ident,contract=p['contract'])
            if lang in ('python','julia'):
                row.update(status='unsupported',reason='Baseline uses dynamic execution; no mandatory static rejection of this expression.')
            elif p['kind']=='static-boundary':
                row.update(status='unsupported',reason='Baseline checked constructors validate numeric range at runtime, not mandatory compile-time literal checking.')
            elif ident not in IDS:
                row.update(status='unsupported',reason='Pilot implements trit and ti<2>, not a separate ti<1> type; no exact width-one nominal mapping.')
            elif not exe:
                row.update(status='pending',reason='Compiler unavailable.')
            else:
                good,bad=EXPRS[lang][IDS.index(ident)]
                valid=compile_probe(lang,exe,good,Path(tmp),ident+'-valid')
                invalid=compile_probe(lang,exe,bad,Path(tmp),ident+'-invalid')
                # A successful valid control and expected type-error category are essential.
                passed=valid['result']['exit']==0 and invalid['result']['exit'] not in (None,0) and bool(re.search(PATTERNS[lang],invalid['result']['stderr']))
                row.update(status='supported/pass' if passed else 'supported/fail',valid=valid,invalid=invalid)
            results.append(row)
    return dict(language=lang,toolchain=run([exe,'--version']) if exe else None,probes=results,
                source_hashes={str(p.relative_to(HERE)):sha(p) for p in sources(lang)})


def main():
    p=argparse.ArgumentParser(description=__doc__); p.add_argument('--out',type=Path,required=True)
    p.add_argument('--languages',nargs='+',choices=LANGS,default=list(LANGS)); a=p.parse_args()
    verify_inputs(); ref=json.loads((ROOT/'TB2D/contract-manifest.json').read_text())
    probes=[x for x in ref['probes'] if x['status']=='reject']; assert len(probes)==21
    results=[assess(lang,probes) for lang in a.languages]
    for result in results:
        counts={}
        for r in result['probes']: counts[r['status']]=counts.get(r['status'],0)+1
        print(result['language'],counts)
    save(a.out.resolve(),dict(study='TB-3B-S',results=results,
         note='Baseline-specific capabilities, not a claim about all possible language implementations. Unsupported is not failure or a source-size penalty.'))
    return int(any(r['status']=='supported/fail' for x in results for r in x['probes']))

if __name__=='__main__': sys.exit(main())
