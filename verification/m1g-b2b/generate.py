"""Independent small-state oracle for the approved family-6 ownership ABI.

This uses abstract register provenance, a flat page set, and relative
object dictionaries, not the implementation's token/table/arena classes.
Rows represent actual guest instructions, not direct C# service calls.
"""
from dataclasses import dataclass, field
import random

W = 729
TOP = 387420489
CAPACITY = 8
REGS = (0, 1, 2, 6, 7, 8)


def pack(slot, generation):
    def center(n, radix):
        return n if n <= radix // 2 else n - radix
    return center(slot, 531441) + 531441 * center(generation, 14348907)


@dataclass
class Record:
    generation: int
    kind: str
    start: int
    words: int
    data: dict = field(default_factory=dict)

    @property
    def pages(self):
        return set(range(self.start // W, (self.start + self.words - 1) // W + 1))


class Model:
    def __init__(self):
        self.reg = [(0, None, False)] * 9
        self.records = {}
        self.gens = {}
        self.resident = {0}

    def pages(self, kind=None):
        pages = {0} if kind is None else set()
        for record in self.records.values():
            if kind is None or record.kind == kind:
                pages |= record.pages
        return pages

    def ref(self, i):
        _, tag, _ = self.reg[i]
        if tag and tag[0] in self.records and self.records[tag[0]].generation == tag[1]:
            return self.records[tag[0]]
        return None

    def owner(self, i):
        return self.reg[i][2]

    def allocate(self, kind, start, words):
        slot = next(n for n in range(1, 531441) if n not in self.records)
        generation = self.gens.get(slot, 0) + 1
        self.gens[slot] = generation
        self.records[slot] = Record(generation, kind, start, words)
        self.reg[0] = (pack(slot, generation), (slot, generation), True)

    def release(self):
        _, tag, _ = self.reg[0]
        self.reg[0] = (0, None, False)
        if not any(t == tag and owner for _, t, owner in self.reg):
            del self.records[tag[0]]
            self.resident &= self.pages()

    def exec(self, opcode, a, b):
        if opcode == "LI":
            if self.owner(a):
                return "OwnershipViolation"
            self.reg[a] = (b, None, False)
        elif opcode == "MOV":
            word, tag, _ = self.reg[b]
            if tag is not None and self.ref(b) is None:
                return "InvalidHandle"
            if a != b:
                if self.owner(a):
                    return "OwnershipViolation"
                self.reg[a] = (word, tag, False)
        elif opcode == "SYS":
            return self.service(self.reg[5][0])
        return "Success"

    def service(self, selector):
        v = [r[0] for r in self.reg]
        if selector == 4376:
            if self.owner(0) or self.owner(2):
                return "AccessDenied"
            if not 0 < v[0] <= TOP // W or v[2] not in (-1, 0, 1):
                return "InvalidSystemCall"
            pages = self.pages()
            if len(pages) + v[0] > CAPACITY:
                return "MemoryLimitExceeded"
            start = 1
            while any(p in pages for p in range(start, start + v[0])):
                start += 1
            self.allocate("raw", start * W, v[0] * W)
            self.reg[2] = (start * W, None, False)
        elif selector == 4378:
            if any(self.owner(i) for i in (0, 2, 3)):
                return "AccessDenied"
            if v[0] != 27:
                return "ObjectTypeMismatch"
            if not 0 < v[2] <= TOP:
                return "InvalidSystemCall"
            if v[3] < 0 or v[3] + v[2] > TOP:
                return "ObjectBounds"
            start, n = v[3], v[2]
            pages = Record(0, "object", start, n).pages
            if pages & ({0, TOP // W - 1} | self.pages("raw")):
                return "MemoryLimitExceeded"
            if any(r.kind == "object" and start < r.start + r.words and r.start < start + n
                   for r in self.records.values()):
                return "MemoryLimitExceeded"
            if len(pages | self.pages()) > CAPACITY:
                return "MemoryLimitExceeded"
            self.allocate("object", start, n)
        elif selector == 4381:
            if self.owner(3) or self.owner(4):
                return "AccessDenied"
            a, b = v[3], v[4]
            if a not in REGS or b not in REGS:
                return "InvalidSystemCall"
            if self.ref(a) is None:
                return "InvalidHandle"
            if not self.owner(a):
                return "OwnershipViolation"
            if a != b:
                if self.owner(b):
                    return "OwnershipViolation"
                self.reg[b], self.reg[a] = self.reg[a], (0, None, False)
        elif selector in (4377, 4379, 4380, 4382, 4383):
            record = self.ref(0)
            if record is None:
                return "InvalidHandle"
            if selector == 4379:
                if record.kind == "raw" or self.owner(2):
                    return "OwnershipViolation"
                self.reg[2] = (*self.reg[0][:2], True)
            elif selector in (4377, 4380):
                if record.kind != ("raw" if selector == 4377 else "object"):
                    return "ObjectTypeMismatch"
                if not self.owner(0):
                    return "OwnershipViolation"
                self.release()
            else:
                if record.kind != "object":
                    return "ObjectTypeMismatch"
                if self.owner(3):
                    return "AccessDenied"
                if not 0 <= v[3] < record.words:
                    return "ObjectBounds"
                if selector == 4382:
                    if self.owner(2):
                        return "OwnershipViolation"
                    self.reg[2] = (record.data.get(v[3], 0), None, False)
                else:
                    if self.owner(2):
                        return "AccessDenied"
                    record.data[v[3]] = v[2]
                    self.resident.add((record.start + v[3]) // W)
        else:
            return "InvalidSystemCall"
        return "Success"

    def snapshot(self):
        registers = ",".join(f"{w}:{int(t is not None)}:{int(o)}" for w, t, o in self.reg)
        return [registers, len(self.pages()), len(self.resident), len(self.records),
                sum(o for _, _, o in self.reg),
                sum(r.kind == "object" for r in self.records.values()),
                sum(v != 0 for r in self.records.values() for v in r.data.values())]


def generate():
    rng = random.Random(20261227)
    for scenario in range(8):
        m = Model()
        rows = []

        def emit(op, a=0, b=0):
            status = m.exec(op, a, b)
            rows.append([scenario, op, a, b, status, *m.snapshot()])

        def li(a, b):
            emit("LI", a, b)

        def mov(a, b):
            emit("MOV", a, b)

        def call(s):
            li(5, s)
            emit("SYS")

        def transfer(a, b):
            li(3, a)
            li(4, b)
            call(4381)

        # Small deterministic spine guarantees every service executes,
        # including raw/managed reuse in the shared slot namespace.
        li(0, 2); li(2, 1); call(4376)
        mov(6, 0); call(4379); call(4382); transfer(0, 7)
        mov(0, 6); call(4377); transfer(7, 0); call(4377)
        mov(0, 6)  # stale borrow
        li(0, 27); li(2, 3); li(3, W); call(4378)
        li(3, 2); li(2, 77); call(4383); call(4382)
        call(4379); transfer(2, 8); call(4380)
        mov(0, 8); call(4380); transfer(8, 0); call(4380)
        li(0, pack(1, 2)); call(4382)  # forged numeric

        for _ in range(120):
            # Bias toward valid owner operations while deliberately retaining
            # live/stale aliases and competing for register destinations.
            action = rng.randrange(12)
            if action < 2:
                li(0, rng.choice([1, 2, 3, 8, 0, -1]))
                li(2, rng.choice([-1, 0, 1, 2]))
                call(4376)
            elif action < 4:
                li(0, rng.choice([27, 27, 27, 26]))
                li(2, rng.choice([1, 3, 730, 0]))
                li(3, rng.choice([W, W+2, 2*W, 4*W-1, 6*W, TOP-1, -1]))
                call(4378)
            elif action == 4:
                transfer(rng.choice(REGS), rng.choice(REGS))
            elif action == 5:
                mov(rng.choice(REGS), rng.choice(REGS))
            elif action == 6:
                owned = [i for i in REGS if m.owner(i)]
                if owned and not m.owner(0):
                    transfer(rng.choice(owned), 0)
                call(4377 if rng.randrange(2) else 4380)
            elif action == 7:
                call(4379)
            elif action < 10:
                li(3, rng.choice([0, 1, 2, 729, -1]))
                if action == 8:
                    li(2, rng.randint(-100, 100))
                    call(4383)
                else:
                    call(4382)
            elif action == 10:
                li(rng.choice(REGS), rng.choice([0, pack(1, 1), 9]))
            else:
                call(4394)  # first unbound selector after M1J-F
        emit("HALT")
        assert len(rows) < W, len(rows)
        yield from rows


if __name__ == "__main__":
    for row in generate():
        print(*row, sep="\t")
