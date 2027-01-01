"""Recompute full and dependency-adjusted LB-1 metrics from verified sources."""
import argparse
import csv
import io
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import tokenize
from suite import CLI, ROOT, RUST, ORIGINAL, LANG, FIELDS, VIEWS, read_csv, require, verified

sys.path.insert(0, str(RUST.parent))
from run import token_counts as rust_counts
sys.path.pop(0)


# Load archived non-Rust and Rust source metric values keyed by case, language and view; return
# a lookup.
def original_values():
    values = {}
    aliases = {info['label']:key for key,info in LANG.items()}
    for row in read_csv(ORIGINAL):
        name = row['file'].removeprefix('samples/').rsplit('.',1)[0]
        for view, prefix in [('full',''), ('no_imports','no_imports_')]:
            values[name, aliases[row['language']],view] = [int(row[prefix+k]) for k in FIELDS]
    for row in read_csv(RUST/'metrics.csv'):
        values[row['case_id'],'rust',row['view']] = [int(row[k]) for k in FIELDS]
    return values


# Require rows to reproduce the archived metrics and item hashes exactly; reject missing,
# duplicate or changed measurements.
def verify_values(items, rows):
    expected = original_values()
    hashes = {(r['case_id'],r['language']):r['sha256'] for r in items}
    require(len(rows) == len(expected) == 2*len(hashes), 'Measurement count mismatch')
    for r in rows:
        k = r['case_id'],r['language'],r['view']
        require(r['sha256'] == hashes.get(k[:2]), f'Hash mismatch {k}')
        require([int(r[f]) for f in FIELDS] == expected.pop(k,None), f'Duplicate or changed measurement {k}')
    require(not expected, 'Missing measurements')


# Tokenize text with Python's lexer, reject errors and return the count of nontrivia tokens.
def python_tokens(text):
    skip = {'NL','NEWLINE','INDENT','DEDENT','ENCODING','COMMENT','ENDMARKER'}
    tokens = list(tokenize.generate_tokens(io.StringIO(text).readline))
    require(not any(t.type == tokenize.ERRORTOKEN for t in tokens), 'Invalid Python token')
    return sum(tokenize.tok_name[t.type] not in skip and bool(t.string) for t in tokens)


# Lex text with Clang C++20 raw tokens; require complete coverage and return non-comment, non-
# whitespace token count.
def cpp_tokens(text):
    p = subprocess.run(['clang++','-x','c++','-std=c++20','-fsyntax-only','-Xclang','-dump-raw-tokens','-'],
                       input=text,text=True,capture_output=True,check=True,timeout=30)
    seq = re.findall(r"^(\w+) '(.*?)'\t[^\n]*Loc=<<stdin>:\d+:\d+>",p.stderr,re.M|re.S)
    require(''.join(t for _,t in seq)==text, 'Incomplete Clang token stream')
    require(all(t.isspace() for k,t in seq if k=='unknown'), 'Unknown Clang token')
    return sum(k not in ('unknown','comment') for k,t in seq)


# Build the actual TRIAD lexer extractor and pass files to it; return the JSON token mapping.
def triad_tokens(files):
    lexer = ROOT/'languages/triad/lexer'
    subprocess.run(['dotnet','build',lexer/'Lex.csproj','-c','Release','-p:NuGetAudit=false',
                    '-p:UseSharedCompilation=false','--nologo','-v:q'],check=True,timeout=90)
    command = ['dotnet',lexer/'bin/Release/net10.0/Lex.dll',CLI.parent/'TRIAD.Compiler.dll',*files]
    return json.loads(subprocess.check_output(command,cwd=ROOT,timeout=45))


# Return text without recognized leading include/import/use lines for the dependency-adjusted
# view.
def strip(text):
    return ''.join(l for l in text.splitlines(True) if not l.startswith(('#include','import ','from ','use ')))


# Verify folder run evidence, tokenize actual sources, reconcile counts against archived values
# and write a new source metrics CSV.
def measure(folder):
    items = verified(folder)
    sources = [(r,(ROOT/r['path']).read_text(encoding='utf8')) for r in items]
    tri = triad_tokens([r['path'] for r in items if r['language']=='triad'])
    streams = [s for r,t in sources if r['language']=='rust' for s in (t,strip(t))]
    with tempfile.TemporaryDirectory() as tmp:
        rust = iter(rust_counts('rustc',Path(tmp),streams))
    rows = []
    for item, text in sources:
        for view, src in zip(VIEWS,(text,strip(text))):
            lang = item['language']
            if lang == 'triad':
                tokens = tri[item['path']]
                require(''.join(''.join(tokens).split())==''.join(src.split()), 'TRIAD coverage mismatch')
                n = len(tokens)
            elif lang == 'rust':
                n = next(rust)
            elif lang == 'python':
                n = python_tokens(src)
            elif lang == 'cpp':
                n = cpp_tokens(src)
            else:
                raise ValueError(lang)
            rows.append(dict(item,view=view,lines=sum(bool(l.strip()) for l in src.splitlines()),
                             characters=len(src.replace('\n','')),non_whitespace_characters=len(''.join(src.split())),
                             tokens=n))
    verify_values(items,rows)
    with (folder/'source-metrics.csv').open('x',newline='',encoding='utf8') as f:
        w = csv.DictWriter(f,fieldnames=list(rows[0]),lineterminator='\n')
        w.writeheader()
        w.writerows(rows)
    print(len(rows),'measurement rows agree with the archives')


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    measure(parser.parse_args().folder)
