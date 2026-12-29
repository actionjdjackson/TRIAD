"""Emit independent M1J-A vectors using balanced digits, low field first."""
from balanced import word

N = 3**18
P = 3**12


def vectors():
    ordinal = 0
    for kind, rights in [(0, (-1, 0, 1)), (1, (-1, 0, 1)), (2, (0,)), (3, (1,)), (4, (0, 1))]:
        for right in rights:
            for start in ([0] if kind == 2 else [0, 728, 729, P//2, P//2+1, P-1]):
                for users in ([0, 1, 728, 729] if (kind, right) == (1, 1) else [0]):
                    backing = (1, 3**27//2, 729)[ordinal % 3]
                    ordinal += 1
                    packed = word((start, 12), (users, 7), (kind, 2), (right % 3, 1), (1, 5))
                    yield 'P', backing, start, users, kind, right, backing, packed
    for typ in [1, 27, 9841, 9842, 19682, 19683, N//2, N//2+1, N-1, N, 5*N, 2**31-1]:
        for start, extent in [(0, 1), (0, N), (N-1, 1), (N//2+1, N//2), (P-1, 8192)]:
            for length in sorted({0, 1, extent//2, extent}):
                fields = [(typ // 3**b) % 3**9 for b in (0, 9, 18)]
                yield ('O', typ, start, extent, length,
                       word((start, 18), (fields[0], 9)),
                       word((extent-1, 18), (fields[1], 9)),
                       word((length % N, 18), (fields[2], 2), (1 + (length == N), 7)))


if __name__ == '__main__':
    for row in vectors():
        print(*row, sep='\t')
