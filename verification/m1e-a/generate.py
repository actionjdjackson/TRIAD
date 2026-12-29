"""Independent M1 local-handle oracle; imports no TRIAD code."""
from dataclasses import dataclass
from random import Random

SEED = 20261227
SCENARIOS, STEPS, LIMIT, MAX_OWNERS = 8, 300, 5, 3
MAX_GENERATION = 14348906


def packed(slot, generation):
    # Independent field encoding using residues in symmetric intervals.
    def center(x, radix):
        return (x + radix // 2) % radix - radix // 2
    return center(slot, 531441) + 531441 * center(generation, 14348907)


@dataclass(frozen=True)
class Ref:
    word: int = 0
    ctx: int = -1
    slot: int = 0
    gen: int = 0
    owner: int = 0


class Table:
    def __init__(self, ctx, seed):
        self.ctx = ctx
        self.generations = [0] * LIMIT
        self.generations[0] = seed
        self.slots = [set() for _ in range(LIMIT)]
        self.serial = 0

    def resolve(self, ref):
        if ref.ctx != self.ctx or ref.slot not in range(1, LIMIT + 1):
            return None
        index = ref.slot - 1
        owners = self.slots[index]
        if ref.gen != self.generations[index] or not owners or (ref.owner and ref.owner not in owners):
            return None
        if ref.word != packed(ref.slot, ref.gen):
            return None
        return owners

    def owner(self, slot, gen):
        self.serial += 1
        self.slots[slot - 1].add(self.serial)
        return Ref(packed(slot, gen), self.ctx, slot, gen, self.serial)

    def install(self):
        for index, owners in enumerate(self.slots):
            if not owners and self.generations[index] < MAX_GENERATION:
                self.generations[index] += 1
                return "Success", self.owner(index + 1, self.generations[index])
        return "HandleLimitExceeded", Ref()

    def ledger(self):
        live = sum(bool(s) for s in self.slots)
        total = sum(len(s) for s in self.slots)
        retired = sum(not s and g == MAX_GENERATION for s, g in zip(self.slots, self.generations))
        return live, total, retired, LIMIT - live - retired


def rows():
    rng = Random(SEED)
    for scenario in range(SCENARIOS):
        seed = MAX_GENERATION - 2 if scenario % 2 else 0
        tables = [Table(i, seed) for i in range(2)]
        refs = [Ref()]
        for step in range(STEPS):
            ctx = rng.randrange(2)
            op = rng.choice(["install"] * 3 + ["borrow", "retain", "move", "release"] * 2 +
                            ["inspect", "numeric", "duplicate"])
            # Mandatory equally encoded foreign slots and retirement prefix.
            if step < 8:
                op, ctx, source = [
                    ("install", 0, 0), ("install", 1, 0),
                    ("inspect", 1, 1), ("borrow", 0, 1),
                    ("release", 0, 1), ("install", 0, 0),
                    ("release", 0, 4), ("install", 0, 0)
                ][step]
                # index 4 is the new owner produced after the first release.
            else:
                viable = [n for n, r in enumerate(refs) if tables[ctx].resolve(r) is not None]
                source = rng.choice(viable) if viable and rng.random() < 0.72 else rng.randrange(len(refs))
            ref, table = refs[source], tables[ctx]
            owners = table.resolve(ref)
            status, result, observation = "Success", Ref(), -1
            if op == "install":
                status, result = table.install()
            elif op == "numeric":
                result = Ref(ref.word)
            elif op == "duplicate":
                result = ref
            elif owners is None:
                status = "InvalidHandle"
            elif op == "inspect":
                observation = len(owners)
            elif op == "borrow":
                result = Ref(ref.word, ref.ctx, ref.slot, ref.gen)
            elif op == "retain":
                if len(owners) == MAX_OWNERS:
                    status = "ReferenceOverflow"
                else:
                    result = table.owner(ref.slot, ref.gen)
            elif not ref.owner:
                status = "OwnershipViolation"
            elif op == "move":
                owners.remove(ref.owner)
                refs[source] = Ref()
                result = table.owner(ref.slot, ref.gen)
            elif op == "release":
                owners.remove(ref.owner)
                refs[source] = Ref()
                observation = int(not owners)
            else:
                raise AssertionError(op)
            if op in ("install", "borrow", "retain", "move", "numeric", "duplicate"):
                refs.append(result)
            yield (scenario, step, seed, ctx, op, source, status, result.word, observation,
                   *tables[0].ledger(), *tables[1].ledger())


if __name__ == "__main__":
    for row in rows():
        print(*row, sep="\t")
