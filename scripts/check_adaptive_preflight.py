"""Compare a Python transcription of C4D's page scan with C4C's set model.

This test does not execute the C# implementation. It exercises only full
growable buffers, using sorted nonzero offsets and valid page ownership.
"""
from collections import Counter
from random import Random
from check_adaptive_push import PAGE, candidates, choose, pages


def scan(limit, source, capacity, neighbors, resident, free, nonzero):
    live = sorted(neighbors + [(source, source + capacity + 3)])
    rejected = []
    for size in candidates(capacity):
        dest = 0
        for start, end in live:
            if start - dest >= size + 3:
                break
            dest = end
        if limit - dest < size + 3:
            rejected.append('logical')
            continue

        remaining, last = free, -1
        writes = [dest, dest + 1, dest + 2] + [dest + 3 + i for i in nonzero]
        for address in writes:
            page = address // PAGE
            if page == last:
                continue
            last = page
            if page not in resident:
                remaining -= 1
            if remaining < 0:
                break
        if remaining < 0:
            rejected.append('staging')
            continue

        append = (dest + 3 + capacity) // PAGE
        if remaining == 0 and append != last and append not in resident:
            for page in range(source // PAGE, (source + capacity + 2) // PAGE + 1):
                if dest // PAGE <= page <= (dest + size + 2) // PAGE:
                    continue
                owners = sum(a // PAGE <= page <= (b - 1) // PAGE for a, b in live)
                if owners == 1 and page in resident:
                    break
            else:
                rejected.append('append')
                continue
        return 'grow', size, dest, tuple(rejected)
    return 'MemoryLimitExceeded', capacity, source, tuple(rejected)


def main():
    rng = Random(3649)
    outcomes = Counter()
    for trial in range(30000):
        capacity = rng.randrange(3100)
        source = rng.randrange(3000)
        end = source + capacity + 3
        limit = end + rng.randrange(9000)
        neighbors = []
        for low, high in [(0, source), (end, limit)]:
            if low < high and rng.random() < 0.75:
                start = rng.randrange(low, high)
                neighbors.append((start, rng.randint(start + 1, high)))
        mapped = pages(source, end).union(*(pages(a, b) for a, b in neighbors))
        resident = pages(source, source + 3) | {p for p in sorted(mapped) if rng.random() < 0.4}
        sample = rng.choices(range(capacity), k=rng.randrange(15)) if capacity else []
        nonzero = sorted({i for i in sample if (source + i + 3) // PAGE in resident})
        args = (limit, source, capacity, neighbors, resident, rng.randrange(5), nonzero)
        expected = choose(*args)
        actual = scan(*args)
        if expected != actual:
            raise AssertionError((trial, args, expected, actual))
        outcomes[actual[0]] += 1
        outcomes.update(actual[-1])
    print('Matched 30000 modeled layouts. Decisions and candidate rejections:', dict(outcomes))


if __name__ == '__main__':
    main()
