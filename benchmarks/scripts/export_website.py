"""Build the static language guide from the verified LB-4 snapshot."""
import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from suite import ROOT, FIELDS, VIEWS, cases, require
from lb4 import LANGUAGES as LANG, RESULTS, verify

GUIDE = ROOT / 'specifications/guide.json'


# Encode data as a JavaScript const named name with optional indent, escaping closing tags and
# line separators; return source text.
def script(name, data, indent=None):
    text = json.dumps(data, indent=indent, ensure_ascii=False,
                      separators=None if indent else (',', ':'))
    text = text.replace('</', '<\\/').replace('\u2028', '\\u2028').replace('\u2029', '\\u2029')
    return f'const {name} = {text};\n'


# Verify the LB-4 snapshot in folder and merge its results with guide presets; return named
# website asset texts without publishing raw diagnostics.
def render(folder=RESULTS, guide=GUIDE):
    records, rows = verify(folder)
    require(list(LANG) == ['triad', 'cpp', 'python', 'rust', 'swift', 'julia'], 'Update guide columns first')
    counts = {(r['case_id'], r['language'], r['view']): [int(r[f]) for f in FIELDS]
              for r in rows}
    runs = {(r['case_id'], r['language']): r for r in records}
    pending = {c['id']: c for c in cases()}
    lessons = json.loads(guide.read_text(encoding='utf8'))
    samples = {lang: {} for lang in LANG if lang != 'triad'}
    metrics = {}
    for lesson in lessons:
        slug = lesson['slug']
        require(slug not in metrics and 0 <= lesson['active'] < len(lesson['cases']),
                f'Invalid lesson {slug}')
        metrics[slug] = []
        for group in samples.values():
            group[slug] = []
        for index, preset in enumerate(lesson['cases'], 1):
            key = f'{slug}/{index}'
            require(key in pending and pending.pop(key)['preset'] == preset['key'],
                    f'Preset mismatch {key}')
            metrics[slug].append([[counts[key, lang, view] for view in VIEWS] for lang in LANG])
            for lang in LANG:
                run = runs[key, lang]
                # Never publish build logs or traceback paths.
                result = (run['stderr'].splitlines()[-1] if run['exit']
                          else run['stdout'].rstrip('\n'))
                sample = dict(src=(ROOT / run['path']).read_text(encoding='utf8'), result=result)
                if lang == 'triad':
                    preset.update(sample, error=bool(run['exit']))
                else:
                    samples[lang][slug].append(sample)
    require(not pending, 'Incomplete guide')
    return {'examples.js': script('lessons', lessons, 1),
            'metrics.js': script('sourceMetrics', metrics),
            'benchmark-summary.csv': (folder/'summary.csv').read_text(encoding='utf8'),
            'benchmark-source-metrics.csv': (folder/'source-metrics.csv').read_text(encoding='utf8'),
            'benchmark-methodology.md': (ROOT.parent/'docs/language-benchmark-methodology.md').read_text(encoding='utf8'),
            **{lang+'.js': script(lang+'Samples', data, 1) for lang, data in samples.items()}}


# Render assets into out via temporary staging, or with check enabled reject missing or
# differing files without writing.
def export(out, check=False):
    files = render()
    if check:
        stale = [name for name, text in files.items()
                 if not (out/name).is_file() or (out/name).read_bytes() != text.encode()]
        require(not stale, 'Missing or stale assets: '+', '.join(stale))
        return
    out.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=out) as tmp:
        for name, text in files.items():
            (Path(tmp)/name).write_bytes(text.encode())
        for name in files:
            (Path(tmp)/name).replace(out/name)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out', type=Path, required=True, help='Website public directory')
    parser.add_argument('--check', action='store_true', help='Compare without writing')
    args = parser.parse_args()
    export(args.out, args.check)
