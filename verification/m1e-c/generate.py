"""Independent DAG ownership oracle: recompute counts from roots and edges.

No M1E-A/B model imports; no per-edge tokens, retain/release cascade queue,
or production backing representation. Repeatedly sweep unowned unpinned nodes
to a fixed point after a successful change.
"""
from collections import Counter
from dataclasses import dataclass, field
from random import Random

SEED = 20261227
SCENARIOS = 12
STEPS = 300
SLOTS = 5
WORDS = 21
MAX_OWNERS = 4
MAX_PINS = 3
MAX_WORD = 3812798742493
NULL = (0, False, 0)


@dataclass
class Object:
    base: int
    slot: int
    word: int
    children: list = field(default_factory=lambda: [0, 0])
    scalar: int = 0


class Model:
    def __init__(self):
        self.objects = {}
        self.refs = [NULL]
        self.pins = [0]
        self.generations = [0] * (SLOTS + 1)
        self.serial = 0
        self.reclaimed = 0

    def counts(self):
        return Counter([oid for oid, own, _ in self.refs if oid and own] +
                       [c for o in self.objects.values() for c in o.children if c])

    def resolve(self, index):
        oid = self.refs[index][0]
        obj = self.objects.get(oid)
        return oid if obj and obj.slot else 0

    def sweep(self):
        while True:
            counts = self.counts()
            dead = []
            for oid, obj in self.objects.items():
                if not counts[oid]:
                    obj.slot = 0
                    if oid not in self.pins:
                        dead.append(oid)
            if not dead:
                return
            for oid in dead:
                del self.objects[oid]
                self.reclaimed += 1

    def reaches(self, start, target):
        frontier = {start}
        seen = set()
        while frontier:
            if target in frontier:
                return True
            seen.update(frontier)
            frontier = {c for oid in frontier for c in self.objects[oid].children if c} - seen
        return False

    def state(self):
        counts = self.counts()
        live = sum(bool(o.slot) for o in self.objects.values())
        pins = sum(bool(p) for p in self.pins)
        edges = sum(bool(c) for o in self.objects.values() for c in o.children)
        n = len(self.objects)
        ledger = [live, sum(counts.values()), 0, SLOTS-live, n, n*3, pins,
                  sum(bool(o.scalar) for o in self.objects.values()), self.reclaimed, n*2, edges]
        entries = []
        for oid, obj in sorted(self.objects.items(), key=lambda x: x[1].base):
            entries.append(':'.join(map(str, [obj.base, obj.word if obj.slot else 0,
                counts[oid], self.pins.count(oid), *[self.objects[c].word if c else 0 for c in obj.children],
                obj.scalar])))
        return ','.join(map(str, ledger)) + '|' + ';'.join(entries)

    def occupied(self, start, except_id=0):
        return any(oid != except_id and start < o.base+3 and o.base < start+3
                   for oid, o in self.objects.items())

    def perform(self, op, a, b, c, d, e):
        result = NULL
        status = 'Success'
        observed = 0
        oid = self.resolve(a) if op not in ('alloc', 'unpin', 'pload', 'pread', 'pwrite') else 0
        obj = self.objects.get(oid)
        counts = self.counts()
        if op == 'alloc':
            free = set(range(1, SLOTS+1)) - {o.slot for o in self.objects.values()}
            if not 0 <= a <= WORDS-3:
                status = 'ObjectBounds'
            elif not free:
                status = 'HandleLimitExceeded'
            elif self.occupied(a):
                status = 'MemoryLimitExceeded'
            else:
                slot = min(free)
                self.generations[slot] += 1
                self.serial += 1
                word = slot + 531441*self.generations[slot]
                self.objects[self.serial] = Object(a, slot, word)
                result = (self.serial, True, word)
        elif op == 'numeric':
            result = (0, False, self.refs[a][2])
        elif op == 'unpin':
            if not self.pins[a]:
                status = 'InvalidHandle'
            else:
                self.pins[a] = 0
                self.sweep()
        elif op in ('pload', 'pread', 'pwrite'):
            oid = self.pins[a]
            obj = self.objects.get(oid)
            status, result, observed = self.access(op[1:], obj, b, c)
        elif not oid:
            status = 'InvalidHandle'
        elif op == 'release':
            if not self.refs[a][1]:
                status = 'OwnershipViolation'
            else:
                observed = obj.base+1 if counts[oid] == 1 else 0
                self.refs[a] = NULL
                self.sweep()
        elif op in ('borrow', 'retain'):
            if op == 'retain' and counts[oid] == MAX_OWNERS:
                status = 'ReferenceOverflow'
            else:
                result = (oid, op == 'retain', obj.word)
        elif op == 'pin':
            if sum(bool(p) for p in self.pins) == MAX_PINS:
                status = 'ReferenceOverflow'
            else:
                observed = 1
        elif op == 'relocate':
            if not 0 <= b <= WORDS-3:
                status = 'ObjectBounds'
            elif oid in self.pins:
                status = 'ObjectBusy'
            elif self.occupied(b, oid):
                status = 'MemoryLimitExceeded'
            else:
                obj.base = b
        elif op in ('load', 'read', 'write'):
            status, result, observed = self.access(op, obj, b, c)
        elif op in ('store', 'batch'):
            fields = [(b,c)] + ([(d,e)] if op == 'batch' else [])
            proposal = obj.children[:]
            added = Counter()
            visited = set()
            for offset, ref in fields:
                if not 0 <= offset < 3:
                    status = 'ObjectBounds'
                elif offset == 2 or offset in visited:
                    status = 'OwnershipViolation'
                else:
                    visited.add(offset)
                    child = self.resolve(ref)
                    if not child and self.refs[ref] != NULL:
                        status = 'InvalidHandle'
                    elif child != obj.children[offset]:
                        if child and self.reaches(child, oid):
                            status = 'OwnershipViolation'
                        else:
                            if child:
                                added[child] += 1
                                if counts[child] + added[child] > MAX_OWNERS:
                                    status = 'ReferenceOverflow'
                            proposal[offset] = child
                if status != 'Success':
                    break
            if status == 'Success':
                obj.children = proposal
                self.sweep()
        else:
            raise AssertionError(op)
        if op in ('alloc', 'numeric', 'borrow', 'retain', 'load', 'pload'):
            self.refs.append(result)
            observed = result[2]
        if op == 'pin':
            self.pins.append(oid if status == 'Success' else 0)
        return status, observed

    def access(self, op, obj, offset, value):
        if obj is None:
            return 'InvalidHandle', NULL, 0
        if not 0 <= offset < 3:
            return 'ObjectBounds', NULL, 0
        if op == 'load':
            if offset == 2:
                return 'OwnershipViolation', NULL, 0
            child = obj.children[offset]
            return 'Success', (child, False, self.objects[child].word) if child else NULL, 0
        if offset != 2:
            return 'OwnershipViolation', NULL, 0
        if op == 'write':
            obj.scalar = value
            return 'Success', NULL, 0
        assert op == 'read'
        return 'Success', NULL, obj.scalar


def rows():
    rng = Random(SEED)
    prefix = [
        ('alloc',0,0,0,0,0), ('alloc',3,0,0,0,0), ('alloc',6,0,0,0,0),
        ('batch',1,0,2,1,2), ('store',2,0,3,0,0), ('store',3,0,1,0,0),
        ('retain',2,0,0,0,0), ('batch',1,0,2,1,2), # self replacement at count 4
        ('batch',1,0,3,1,1), # late cycle, earlier planned replacement unchanged
        ('write',1,0,42,0,0), ('write',1,2,-91,0,0), ('relocate',1,12,0,0,0),
        ('pin',1,0,0,0,0), ('release',2,0,0,0,0), ('release',4,0,0,0,0),
        ('release',3,0,0,0,0), ('release',1,0,0,0,0), ('pload',1,0,0,0,0),
        ('load',5,0,0,0,0), ('unpin',1,0,0,0,0), ('load',5,0,0,0,0),
        ('alloc',12,0,0,0,0),
    ]
    for scenario in range(SCENARIOS):
        model = Model()
        for step in range(STEPS):
            if step < len(prefix):
                op,a,b,c,d,e = prefix[step]
            else:
                op = rng.choice(['alloc']*5 + ['store','batch']*4 +
                    ['release','load','borrow','retain','pin','unpin','pload','read','write','relocate']*2 +
                    ['numeric','pread','pwrite'])
                refs = [i for i in range(len(model.refs)) if model.resolve(i)]
                roots = [i for i in refs if model.refs[i][1]]
                pins = [i for i,p in enumerate(model.pins) if p]
                def pick(good, n):
                    return rng.choice(good) if good and rng.random() < .85 else rng.randrange(n)
                a = pick(roots if op=='release' else refs, len(model.refs))
                b = rng.choice([0,0,1,1,2,-1,3])
                c = pick([0]+refs, len(model.refs))
                d = 1-b if rng.random()<.7 else rng.randrange(-1,4)
                e = pick([0]+refs, len(model.refs))
                if op == 'alloc':
                    a = rng.randrange(0,20,3) if rng.random()<.8 else rng.randrange(0,22)
                if op in ('unpin','pload','pread','pwrite'):
                    a = pick(pins,len(model.pins))
                if op in ('write','pwrite'):
                    c = rng.choice([0,1,-1,19,-42,MAX_WORD,-MAX_WORD])
                if op == 'relocate':
                    b = rng.randrange(-1,22)
            pre = model.state()
            status, observed = model.perform(op,a,b,c,d,e)
            post = model.state()
            if status != 'Success':
                assert pre == post, (scenario,step,op,status)
            yield scenario,step,op,a,b,c,d,e,status,observed,post


if __name__ == '__main__':
    for row in rows():
        print(*row, sep='\t')
