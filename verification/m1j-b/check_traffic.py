"""Replay the J-B vector addresses independently and check the measured line."""
from pathlib import Path
import re
import sys

W = 729
N = 8192
BASE = W * (W - 1)


def expected():
    # Only the code and two input arrays are materialized before the run.
    frames = {0} | {address // W for address in range(BASE, BASE + 2*N)}
    pages = frames | {address // W for address in range(BASE + 2*N, BASE + 3*N)}
    regions = {page // W for page in pages}
    walks = backing_reads = backing_writes = 0

    def access(address, store=False):
        nonlocal walks, backing_reads, backing_writes
        page = address // W
        assert page in pages
        walks += 1
        if store:
            backing_reads += 2  # check whether the store needs a frame
            if page not in frames:
                frames.add(page)
                backing_reads += 2  # publication revalidates the slot
                backing_writes += 2
        assert page in frames
        backing_reads += 2  # resolve payload

    for pc in range(4):
        access(pc)
    for index in range(N):
        for pc in range(4, 14):
            access(pc)
            if pc == 4:
                access(BASE + index)
            elif pc == 5:
                access(BASE + N + index)
            elif pc == 7:
                access(BASE + 2*N + index, store=True)
            elif pc == 13 and index + 1 < N:
                access(4)  # taken branch verifies the target
    access(14)
    assert frames == pages
    return dict(walks=walks, mapReads=3*walks, mapWrites=0,
                backingReads=backing_reads, backingWrites=backing_writes,
                mapPeak=len(regions) + 2*len(pages), backingPeak=2*len(pages))


if __name__ == '__main__':
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).with_name('vector-traffic.txt')
    rows = [line for line in path.read_text().splitlines() if line.strip().startswith('walks=')]
    if len(rows) != 1:
        raise SystemExit('Expected one vector traffic line from the detailed test log')
    actual = {name: int(value) for name, value in re.findall(r'([a-zA-Z]+)=(\d+)', rows[0])}
    reference = expected()
    if actual != reference:
        raise SystemExit(f'Mismatch: measured {actual}, expected {reference}')
    print('Verified', actual)
