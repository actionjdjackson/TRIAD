"""Check D4A coverage and summarize paired, unprofiled host samples."""
import argparse
import csv
from itertools import product
from pathlib import Path
from statistics import median


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def key(row):
    return (int(row["slots"]), int(row["populated"]), int(row["batch"]), int(row["writers"]),
            row["last_use"], row["representation"])


def summarize(directory, control=None):
    modes = ("eager", "identity")
    expected = {(c, n, b, k, last, mode) for c in (6, 100, 725)
                for n in {1, (c+3)//4, (c+1)//2, c}
                for b, k, last, mode in product((1, 4), range(5), ("False", "True"), modes)}
    work = {}
    for row in read(directory / "work.csv"):
        k = key(row)
        require(k in expected and k not in work, f"Unexpected or duplicate work row {k}")
        c, n, batch, writers, last_use, mode = k
        live = batch if last_use == "True" else 4
        eager = mode == "eager"
        peak = 10 + ((1 + live) * (c + 4) if eager else
                     2 * (1 + live) + (1 + min(live, writers)) * (c + 4))
        result = int("".join(("2" if i <= writers else "1") + str(int(n == c))
                             for i in range(1, 6)), 3)
        volume = 10 + 5 * (c + 4) if eager else 20 + (writers + 1) * (c + 4)
        checks = dict(result=result, peak_heap_words=peak, allocated_words=volume,
                      released_words=volume, constructed_slots=n * (4 if eager else writers),
                      guest_steps=626 + writers * 7 + (n - 1) * 29 + 90 * (last_use == "True"),
                      eager_copies=4 if eager else 0, snapshots=0 if eager else 4,
                      detachments=0 if eager else writers)
        for column, value in checks.items():
            require(int(row[column]) == value, f"{k} differs in {column}")
        work[k] = row
    require(set(work) == expected, "Incomplete work matrix")
    if control:
        seen = set()
        for row in read(control):
            if int(row["batch"]) == 2:
                continue
            row["populated"] = row["slots"] if row["density"] == "dense" else "1"
            k = key(row)
            require(k in work and k not in seen, f"Unexpected D3 row {k}")
            for column in work[k]:
                require(row[column] == work[k][column], f"D3 differs at {k} in {column}")
            seen.add(k)
        require(seen == {k for k in expected if k[1] in (1, k[0])}, "Incomplete D3 control")

    samples = {k: {} for k in expected if k[0] == 725 and (k[3] in (1, 3) or k[1] in (1, k[0]))}
    for row in read(directory / "timing.csv"):
        k = key(row)
        index = int(row["round"])
        require(k in samples and -6 <= index < 16 and index not in samples[k],
                f"Unexpected or duplicate timing row {k} round {index}")
        require(int(row["position"]) == ((index & 1) ^ modes.index(k[-1])), f"Order mismatch {k}")
        for column in ("image_sha256", "result", "guest_steps"):
            require(row[column] == work[k][column], f"Timing mismatch {k} in {column}")
        ticks, frequency, allocated = map(int, (row["ticks"], row["frequency"], row["thread_bytes"]))
        require(ticks > 0 and frequency > 0 and allocated >= 0, f"Invalid host sample {k}")
        samples[k][index] = (ticks * 1e6 / frequency, allocated)
    require(all(len(v) == 22 for v in samples.values()), "Incomplete timing pairs")

    summary = []
    for k in sorted(samples):
        if k[-1] != "eager":
            continue
        fields = dict(zip(("slots", "populated", "batch", "writers", "last_use"), k[:-1]))
        measurements = []
        for mode in modes:
            series = samples[k[:-1] + (mode,)]
            times, sizes = zip(*(series[i] for i in range(16)))
            drift = median(times[8:]) / median(times[:8]) - 1
            fields[mode + "_median_us"] = median(times)
            fields[mode + "_median_thread_bytes"] = median(sizes)
            fields[mode + "_drift_pct"] = 100 * drift
            fields[mode + "_drift_warning"] = abs(drift) > 0.10
            measurements.append(times)
        ratios = [i / e for e, i in zip(*measurements)]
        fields["median_paired_identity_over_eager"] = median(ratios)
        fields["identity_faster_rounds"] = sum(r < 1 for r in ratios)
        summary.append(fields)
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--control", type=Path, help="Optional original D3 work.csv")
    args = parser.parse_args()
    rows = summarize(args.directory, args.control)
    with (args.directory / "summary.csv").open("x", encoding="utf-8", newline="") as output:
        writer = csv.DictWriter(output, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    warnings = sum(r["eager_drift_warning"] or r["identity_drift_warning"] for r in rows)
    print(f"480 work rows, 56 timing comparisons, {warnings} comparisons with drift warnings")
