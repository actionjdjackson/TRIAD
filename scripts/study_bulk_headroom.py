"""Offline D7C-2B-2F study. Reads the audited standard archive without extracting it."""
import collections
import hashlib
import itertools
import json
import sys
import zipfile

HEADER = 4
STANDARD = '95daabdba5abc654f7d838790f18a7fd981d5c8f5b79e9d9fe5b44cd9203fae0'


# Check the standard archive digest at path, verify terminal fault instructions and images, and
# print grouped failure attribution counts.
def attribute(path):
    with open(path, 'rb') as f:
        if hashlib.sha256(f.read()).hexdigest() != STANDARD:
            raise ValueError('Expected the original D2E standard ZIP')
    counts = collections.Counter()
    with zipfile.ZipFile(path) as z:
        rows = [json.loads(line) for line in z.read('experiment/attempts.jsonl').splitlines()]
        for r in rows:
            o = r['profiled']
            if o != r['unprofiled']:
                raise ValueError('Execution mismatch')
            if not o['Trap']:
                continue
            variant = 'atomic' if r['bulk'] else 'copy'
            base = 'experiment/%s-%s-%d/%s/%s/' % (
                r['workload'], r['pattern'], r['n'], r['policy'], variant)
            asm = [s for s in z.read(base + 'program.asm').decode().splitlines()
                   if s and not s.endswith(':') and not s.startswith(';')]
            image = z.read(base + 'program.tvm')
            words = image.decode().splitlines()[3:]
            pc = o['ProgramCounter']
            service = int(o['RegisterWords'].split(',')[5])
            if not (o['Trap'] == 'MemoryLimitExceeded' and len(asm) == len(words)
                    and 0 < pc < len(words) and asm[pc] == 'SYS 13'
                    and asm[pc-1] == f'LI r5, {service}'
                    and words[pc] == '++-+++000000000000000000000'
                    and hashlib.sha256(image).hexdigest() == r['imageHash']):
                raise ValueError((base, pc, service))
            if r['bulk'] and service == 3672:
                # Check the suffix result moves directly into the copy input.
                j = max(i for i in range(pc) if asm[i] == 'LI r5, 3677')
                if not (asm[j+1:j+4] == ['SYS 13', 'MOV r0, r3', 'MOV r6, r0']
                        and asm[j+8] == 'MOV r0, r6'
                        and asm[j+9].startswith('STSP r0, ')
                        and asm[j+9].replace('STSP', 'LDSP') == asm[pc-2]
                        and pc == j+15 and r['metrics']['ManagedStringArrayBulkPopSuccesses'] > 0):
                    raise ValueError((base, asm[j:pc+1]))
            counts[r['workload'], variant, r['policy'], service] += 1
    if len(rows) != 696 or sum(counts.values()) != 264:
        raise ValueError('Matrix changed')
    for name in ('accumulate', 'self-cycle'):
        for variant in ('atomic', 'copy'):
            for policy in ('all', 'adaptive'):
                totals = collections.Counter()
                for (w, v, p, service), n in counts.items():
                    if w == name and variant == v and policy in ('all', p):
                        totals[service] += n
                print(name, variant, policy, sorted(totals.items()))


# Given free address/size extents, return the largest equal word request that can fit twice,
# accounting for the two largest extents.
def pair_limit(free):
    first, second = sorted([0, 0] + [size for _, size in free], reverse=True)[:2]
    return max(first // 2, second)


# First-fit allocate words from free without changing the input; return address and new free
# list, or None if no extent fits.
def take(free, words):
    for i, (addr, size) in enumerate(free):
        if size >= words:
            tail = [(addr + words, size - words)] if size > words else []
            return addr, free[:i] + tail + free[i+1:]
    return None


# Insert old (address, size) into free and coalesce adjacent extents; return a new sorted free
# list.
def release(free, old):
    out = []
    for start, size in sorted(free + [old]):
        if out and sum(out[-1]) == start:
            start, prior = out.pop()
            size += prior
        out.append((start, size))
    return out


# Evaluate legal staged growth candidates for old extent, need elements and policy; return best
# score, new extent and free list, or None if none fit.
def grow(free, old, need, policy):
    cap = old[1] - HEADER
    choices = list(dict.fromkeys(max(need, n) for n in (3*cap, 2*cap, (3*cap+1)//2)))
    best = None
    for new in choices:
        result = take(free, new + HEADER)
        if result is None:
            continue
        addr, pending = result
        after = release(pending, old)
        # Score the largest length that can grow in place and then fund two arrays.
        limit = (max((size for _, size in after), default=0)
                 if policy == 'single' else pair_limit(after))
        score = min(new, limit - HEADER)
        if best is None or score > best[0]:
            best = (score, (addr, new + HEADER), after)
        if policy == 'adaptive':
            break
    return best


# Simulate batch-sized appends for rounds under a word budget and policy plus copies final
# allocations; return completion flag and relocation count.
def run(batch, rounds, budget, policy, copies):
    old, free, moves = (0, HEADER), [(HEADER, budget - HEADER)], 0
    for length in range(batch, batch * rounds + 1, batch):
        if length + HEADER > old[1]:
            plan = grow(free, old, length, policy)
            if plan is None:
                return False, moves
            _, old, free = plan
            moves += 1
    for _ in range(copies):
        result = take(free, batch * rounds + HEADER)
        if not result:
            return False, moves
        _, free = result
    return True, moves


# Exhaustively check the two-allocation bound on small extents, then compare candidate policies
# and print completion and relocation statistics; no guest execution.
def study():
    checks = 0
    for sizes in itertools.product(range(1, 10), repeat=3):
        free = [(20*i, size) for i, size in enumerate(sizes)]
        for words in range(1, 11):
            result = take(free, words)
            fits = bool(result and take(result[1], words))
            if fits != (pair_limit(free) >= words):
                raise ValueError((free, words))
            checks += 1
    print('pair checks', checks)
    for copies, candidate in itertools.product((0, 1, 2), ("single", "pair")):
        counts = collections.Counter()
        delta = 0
        for batch, rounds in itertools.product((7, 31, 80, 127), (5, 9, 13, 17, 23, 29)):
            for budget in range(HEADER, 5*batch*rounds + 21, batch):
                a, b = [run(batch, rounds, budget, p, copies) for p in ('adaptive', candidate)]
                counts[a[0], b[0]] += 1
                if a[0] and b[0]:
                    delta += b[1] - a[1]
        print(candidate, 'extra parents', copies, 'baseline/proposed', sorted(counts.items()),
              'extra moves on shared completions', delta)


if __name__ == '__main__':
    if len(sys.argv) > 1:
        attribute(sys.argv[1])
    study()
