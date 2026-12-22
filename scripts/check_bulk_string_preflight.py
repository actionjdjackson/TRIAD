#!/usr/bin/env python3
"""Independent page-set oracle for D7C-2B-2A growth frame preflight.

Small page sizes and source/destination extents are abstract test cases,
not measured guest hardware. Does not execute the C# VM.
"""
from random import Random


def predicted(source, source_words, dest, dest_words, header, prefix, incoming,
              page_words, resident, owners, free):
    """Monotonic last-page charging, then exclusive old-page credit."""
    last = -1

    def cold(addresses):
        nonlocal last
        count = 0
        for address in addresses:
            page = address // page_words
            if page == last:
                continue
            last = page
            if page not in resident:
                count += 1
        return count

    staging = cold(range(dest, dest + header))
    staging += cold(dest + header + i for i in prefix)
    if staging > free:
        return "staging"
    # incoming offsets are relative to the append position, encoded by caller.
    append = cold(dest + header + i for i in incoming)
    available = free - staging
    first_dest = dest // page_words
    last_dest = (dest + dest_words - 1) // page_words
    if append > available:
        for page in range(source // page_words, (source + source_words - 1) // page_words + 1):
            if not first_dest <= page <= last_dest and owners[page] == 1 and page in resident:
                available += 1
                if available >= append:
                    break
    return "success" if append <= available else "append"


def oracle(source, source_words, dest, dest_words, header, prefix, incoming,
           page_words, resident, owners, free):
    """Explicit backing-page sets across staging, attachment, and detach."""
    old_pages = set(range(source // page_words, (source + source_words - 1) // page_words + 1))
    new_pages = set(range(dest // page_words, (dest + dest_words - 1) // page_words + 1))
    staged = {word // page_words for word in range(dest, dest + header)}
    staged |= {(dest + header + i) // page_words for i in prefix}
    append_pages = {(dest + header + i) // page_words for i in incoming}
    backing = set(resident)
    remaining = free
    for page in staged:
        if page not in backing:
            if remaining == 0:
                return "staging"
            backing.add(page)
            remaining -= 1
    # Source detaches only after all staged writes succeed.
    for page in old_pages - new_pages:
        if owners[page] == 1 and page in backing:
            backing.remove(page)
            remaining += 1
    for page in append_pages:
        if page not in backing:
            if remaining == 0:
                return "append"
            backing.add(page)
            remaining -= 1
    return "success"


def main():
    rng = Random(3676)
    outcomes = {k: 0 for k in ("staging", "append", "success")}
    for _ in range(40_000):
        page = rng.randint(4, 16)
        header = 4
        capacity = rng.randint(0, 6 * page)
        length = rng.randint(0, capacity)
        n = rng.randint(capacity - length + 1, capacity - length + 3 * page)
        new_capacity = max(length + n, 3 * capacity)
        old_words = header + capacity
        new_words = header + new_capacity
        if rng.randrange(2):
            source = rng.randrange(page)
            dest = source + old_words + rng.randrange(2 * page)
        else:
            dest = rng.randrange(page)
            source = dest + new_words + rng.randrange(2 * page)
        old_pages = range(source // page, (source + old_words - 1) // page + 1)
        last = max(source + old_words, dest + new_words) // page
        owners = {p: rng.randint(1, 3) for p in old_pages}
        resident = {p for p in range(last + 1) if rng.randrange(3) == 0}
        # A preexisting resident destination page must have another owner
        # if it does not overlap the old allocation. The old header is live.
        resident.update(range(source // page, (source + header - 1) // page + 1))
        prefix = [i for i in range(length) if rng.randrange(4) == 0]
        resident.update((source + header + i) // page for i in prefix)
        incoming = [length + i for i in range(n) if rng.randrange(4) == 0]
        free = rng.randrange(8)
        args = (source, old_words, dest, new_words, header, prefix, incoming,
                page, resident, owners, free)
        actual = predicted(*args)
        expected = oracle(*args)
        assert actual == expected, (actual, expected, args)
        outcomes[actual] += 1
    print(f"40,000 modeled frame layouts matched: {outcomes}")


if __name__ == "__main__":
    main()
