"""Generate CX2 finite vectors using only Python's standard library."""
from fractions import Fraction as F
from functools import lru_cache
from random import Random


def vectors(p, e):
    unit = 3 ** (p - 1)
    lo, hi = (unit + 1) // 2, (3 * unit - 1) // 2
    emin = -((3**e - 1) // 2)
    emax = -emin - 1
    last = hi + (emax - emin) * unit

    def decode(pair):
        m, exp = pair
        return m * F(3) ** (exp - p + 1)

    @lru_cache(None)
    def candidate(rank):
        if rank <= hi:
            pair = rank, emin
        else:
            page, digit = divmod(rank - hi - 1, unit)
            pair = lo + digit, emin + 1 + page
        return decode(pair), pair

    def encode(pair):
        return '%d:%d' % pair

    def nearest(x, mode):
        # Search monotone ranks including one virtual value beyond max.
        mag = abs(x)
        low, high = 0, last + 1
        while high - low > 1:
            mid = (low + high) // 2
            if candidate(mid)[0] <= mag:
                low = mid
            else:
                high = mid
        gap = 2 * mag - candidate(low)[0] - candidate(high)[0]
        rank = high if gap > 0 or (not gap and mode == 'EvenRank' and low % 2) else low
        if rank > last:
            return '-inf' if x < 0 else '+inf'
        m, exp = candidate(rank)[1]
        return encode((-m if x < 0 else m, exp))

    zero, tiny, top = (0, emin), (1, emin), (hi, emax)
    one, two = (unit, 0), (2 * unit // 3, 1)
    cases = [
        (top, top, top, top), (tiny, tiny, tiny, tiny),
        (top, tiny, top, tiny), (one, one, tiny, zero),
        (tiny, (3, emin), two, zero), ((-3, emin), tiny, two, zero),
        ((lo-1, emin), tiny, tiny, (lo, emin)),
        (top, zero, (1, emin), zero), (zero, zero, zero, one),
        (top, top, (unit, emax-p+1), zero),
        ((hi, 0), (lo, 1), one, (-unit, 0)),
    ]
    rng = Random(20261226 + p)
    for _ in range(32):
        cases.append(tuple((rng.choice([-1, 1]) * rng.randint(lo, hi),
                            rng.randint(-30, 30)) for _ in range(4)))
    for case in cases:
        a, b, c, d = map(decode, case)
        # Three-product identity for multiplication. Solve the division
        # equations by elimination instead of forming the squared norm.
        real = a*c - b*d
        imaginary = (a+b)*(c+d) - a*c - b*d
        if c:
            v = (b - a*d/c) / (c + d*d/c)
            u = (a + v*d) / c
        else:
            u, v = b/d, -a/d
        assert u*c - v*d == a and u*d + v*c == b
        results = (a+c, b+d, a-c, b-d, real, imaginary, u, v, a*a+b*b, a, -b)
        for mode in ('EvenRank', 'TowardZero'):
            yield '\t'.join([str(p), mode, *map(encode, case),
                             *(nearest(x, mode) for x in results)])


if __name__ == '__main__':
    for fmt in [(18, 9), (21, 6)]:
        for row in vectors(*fmt):
            print(row)
