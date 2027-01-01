"""Common LB-1 inventory, source identity, and output contract."""
import csv
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPO = ROOT.parent
SPEC = json.loads((ROOT/'specifications/suite.json').read_text())
LANG = SPEC['languages']
MANIFEST = REPO / SPEC['manifest']
ORIGINAL = ROOT / 'results/lb1-original.csv'
RUST = ROOT / 'languages/rust/baseline'
FIELDS = ('lines', 'characters', 'non_whitespace_characters', 'tokens')
VIEWS = ('full', 'no_imports')
CLI = REPO / 'src/TRIAD.Cli/bin/Release/net10.0/triad.dll'


# Raise ValueError(message) for a false condition.
def require(condition, message):
    if not condition:
        raise ValueError(message)


# Return the SHA-256 hex digest of bytes read from path.
def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


# Create a new formatted UTF-8 JSON file at path containing data, refusing overwrite.
def save(path, data):
    with path.open('x', encoding='utf8') as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write('\n')


# Read the UTF-8 CSV at path and return a list of row mappings.
def read_csv(path):
    with path.open(encoding='utf8', newline='') as f:
        return list(csv.DictReader(f))


# Check the frozen manifest hash and uniqueness of its 47 case IDs; return case records.
def cases():
    require(digest(MANIFEST) == SPEC['manifest_sha256'], 'LB-1 manifest changed')
    rows = json.loads(MANIFEST.read_text(encoding='utf8'))['cases']
    require(len(rows) == len({r['id'] for r in rows}) == 47, 'Expected 47 distinct cases')
    return rows


# Validate manifest, archive and language source hashes, reject extra sources and return the
# ordered benchmark source inventory.
def inventory():
    require(digest(ORIGINAL) == SPEC['original_csv_sha256'], 'Archived CSV changed')
    rust = json.loads((RUST/'verification.json').read_text())
    require(rust['manifest_sha256'] == SPEC['manifest_sha256'], 'Rust manifest mismatch')
    hashes = {r['id']: r['sha256'] for r in rust['cases'] if r['status'] == 'pass'}
    rows = cases()
    require(set(hashes) == {r['id'] for r in rows} and len(rust['cases']) == 47, 'Rust inventory mismatch')
    items = []
    for lang, info in LANG.items():
        folder = ROOT / 'languages' / lang / 'baseline/sources'
        ext = info['extension']
        expected = set()
        for c in rows:
            path = folder / (c['id']+'.'+ext)
            expected.add(path)
            sha = hashes[c['id']] if lang == 'rust' else c['baseline_sha256'][ext]
            require(digest(path) == sha, f'Source hash mismatch: {path}')
            items.append(dict(case_id=c['id'], language=lang, path=str(path.relative_to(ROOT)), sha256=sha))
        require(set(folder.rglob('*.'+ext)) == expected, f'Extra source in {folder}')
    return items


# Render the expected display value from case c, including multiline printed/maximum results
# where applicable.
def expected_text(c):
    value = c['expected']['value']
    if isinstance(value, dict):
        return str(value['printed'])+'\n'+str(value['maximum'])
    return str(c['expected'].get('display',value))


# Check case c, language lang, exit code, stdout and stderr against the expected success or
# overflow contract; return Boolean agreement.
def matches(c, lang, code, stdout, stderr):
    if c['expected']['status'] == 'overflow':
        if code != 1 or stdout:
            return False
        if lang == 'python':
            return stderr.startswith('Traceback (most recent call last):\n') and stderr.endswith(
                '\nOverflowError: outside the two-trit range\n')
        return stderr == {'triad':'Value 5 does not fit ti<2>.\n','cpp':'Overflow','rust':'Overflow\n','swift':'Overflow\n','julia':'Overflow\n'}[lang]
    value = expected_text(c)
    if lang == 'triad':
        path = ROOT/'languages/triad/baseline/sources'/(c['id']+'.triad')
        declared = path.read_text().split('func main() -> ')[1].split(' {')[0]
        value += ' : '+declared
    return code == 0 and not stderr and stdout == value + ('' if lang == 'cpp' else '\n')


# Validate folder's recorded runs against the current locked inventory and output contract;
# return verified source items.
def verified(folder):
    report = json.loads((folder/'verification.json').read_text(encoding='utf8'))
    items = inventory()
    lookup = {c['id']:c for c in cases()}
    require(report['version'] == SPEC['version'] and report['manifest_sha256'] == digest(MANIFEST),
            'Version or manifest mismatch')
    require(len(items) == len(report['runs']), 'Incomplete or duplicate run inventory')
    for item, run in zip(items, report['runs']):
        require(all(run[k] == v for k,v in item.items()), 'Source identity mismatch')
        require(run['status'] == 'pass' and run['build_status'] == 0 and matches(
            lookup[item['case_id']],item['language'],run['exit'],run['stdout'],run['stderr']),
            'Unverified case '+item['path'])
    return items


if __name__ == '__main__':
    print(len(inventory()), 'source hashes verified')
