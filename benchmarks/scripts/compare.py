"""Produce LB-1 paired source-size comparisons, with equal weight per lesson."""
import argparse
from collections import defaultdict
import csv
from pathlib import Path
from statistics import geometric_mean
from measure import verify_values
from suite import verified, read_csv, LANG, VIEWS, FIELDS


# Yield paired TRIAD/comparator totals and lesson-balanced geometric mean ratios with leave-one-
# lesson-out bounds for verified rows and languages.
def summarize(rows, languages=LANG):
    for view in VIEWS:
        values = {(r['language'],r['case_id']):r for r in rows if r['view']==view}
        ids = sorted(k for lang,k in values if lang=='triad')
        for lang in languages:
            if lang == 'triad':
                continue
            for field in FIELDS:
                totals = [0,0]
                groups = defaultdict(list)
                for k in ids:
                    a,b = [int(values[tag,k][field]) for tag in ('triad',lang)]
                    totals[0] += a
                    totals[1] += b
                    groups[k.split('/')[0]].append(a/b)
                means = [geometric_mean(group) for group in groups.values()]
                sensitivity = [geometric_mean(means[:i]+means[i+1:]) for i in range(len(means))]
                yield dict(view=view,measure=field,comparator=languages[lang]['label'],
                           triad_total=totals[0],other_total=totals[1],
                           lesson_balanced_ratio=geometric_mean(means),
                           leave_one_out_min=min(sensitivity),leave_one_out_max=max(sensitivity))


# Validate the source metrics in folder, write a new summary CSV, and print full-source non-
# whitespace ratios.
def compare(folder):
    rows = read_csv(folder/'source-metrics.csv')
    verify_values(verified(folder),rows)
    summary = list(summarize(rows))
    with (folder/'summary.csv').open('x',newline='',encoding='utf8') as f:
        w = csv.DictWriter(f,fieldnames=list(summary[0]),lineterminator='\n')
        w.writeheader()
        w.writerows(summary)
    for row in summary:
        if row['view']=='full' and row['measure']=='non_whitespace_characters':
            print('TRIAD /', row['comparator'],round(row['lesson_balanced_ratio'],4))


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    compare(parser.parse_args().folder)
