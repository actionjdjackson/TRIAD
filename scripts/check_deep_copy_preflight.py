#!/usr/bin/env python3
"""Independent small-address-space model of D6A batch planning.

This checks the algorithm, not the C# implementation or hardware.
A free-extent shadow and cold-page union are compared to a separate
word-bitmap allocator and sequential nonzero-write residency simulation.
"""
from collections import Counter
from random import Random

TRIALS = 20_000


def runs(occupied):
    start = None
    for i, used in enumerate(occupied + [True]):
        if not used and start is None:
            start = i
        elif used and start is not None:
            yield start, i - start
            start = None


def plan(occupied, requests, identifiers):
    if len(requests) > identifiers:
        return None, "identifiers"
    free = list(runs(occupied))
    starts = []
    for size in requests:
        for i, (start, available) in enumerate(free):
            if size <= available:
                starts.append(start)
                free[i] = start + size, available - size
                break
        else:
            return None, "logical"
    return starts, None


def bitmap(occupied, requests, identifiers):
    if len(requests) > identifiers:
        return None, "identifiers"
    words = occupied.copy()
    starts = []
    for size in requests:
        for start in range(len(words) - size + 1):
            if not any(words[start:start + size]):
                words[start:start + size] = [True] * size
                starts.append(start)
                break
        else:
            return None, "logical"
    return starts, None


def page_union(starts, offsets, resident, page, frames):
    cold = set()
    for start, nonzero in zip(starts, offsets):
        for offset in nonzero:
            p = (start + offset) // page
            if p not in resident:
                cold.add(p)
                if len(cold) > frames:
                    return False
    return True


def simulate_writes(starts, offsets, resident, page, frames):
    backing = resident.copy()
    for start, nonzero in zip(starts, offsets):
        for offset in nonzero:
            p = (start + offset) // page
            if p not in backing:
                if frames == 0:
                    return False
                backing.add(p)
                frames -= 1
    return True


def main():
    rng = Random(62041)
    outcomes = Counter()
    for _ in range(TRIALS):
        length = rng.randrange(1, 161)
        occupied = [rng.random() < 0.25 for _ in range(length)]
        original = occupied.copy()
        page = rng.choice((3, 9, 27, 729))
        resident = {i // page for i, used in enumerate(occupied)
                    if used and rng.random() < 0.5}
        saved_resident = resident.copy()
        frames = rng.randrange(7)
        identifiers = rng.randrange(10)
        # Parent capacity can be larger than live length; only selected
        # nonempty slots are written. Distinct identities appear in order.
        capacity = rng.randrange(13)
        live = rng.randrange(capacity + 1)
        slots = [rng.randrange(5) for _ in range(live)]
        distinct = list(dict.fromkeys(x for x in slots if x))
        requests = [capacity + 4] + [rng.randrange(5, 15) for _ in distinct]
        offsets = [[0, 3] + ([1] if live else []) + ([2] if capacity else []) +
                   [i + 4 for i, value in enumerate(slots) if value]]
        offsets += [list(range(4)) + [i for i in range(4, size)
                                     if rng.random() < 0.7]
                    for size in requests[1:]]
        # Candidate plans and independent bitmap placements must agree.
        starts, reason = plan(occupied, requests, identifiers)
        assert (starts, reason) == bitmap(occupied, requests, identifiers)
        if reason:
            outcomes[reason] += 1
        else:
            assert starts is not None
            enough = page_union(starts, offsets, resident, page, frames)
            assert enough == simulate_writes(starts, offsets, resident, page, frames)
            outcomes["accepted" if enough else "frames"] += 1
            if any(a > b for a, b in zip(starts, starts[1:])):
                outcomes["nonmonotonic_plans"] += 1
        assert occupied == original
        assert resident == saved_resident
    assert sum(outcomes[k] for k in ("accepted", "logical", "identifiers", "frames")) == TRIALS
    print(f"OK: {TRIALS:,} batch layouts matched the independent bitmap/page oracle")
    for k in ("accepted", "logical", "identifiers", "frames", "nonmonotonic_plans"):
        print(f"{k}: {outcomes[k]:,}")


if __name__ == "__main__":
    main()
