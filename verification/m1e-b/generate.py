"""Independent dense-memory replay of M1E-B protected backing lifetimes."""
from dataclasses import dataclass
from random import Random

SEED, SCENARIOS, STEPS = 20261228, 8, 300
CAPACITY, SLOTS, OWNERS, PINS = 24, 4, 3, 3
MAX_GEN, MAX_WORD = 14348906, 3812798742493
OK, BAD = "Success", "InvalidHandle"


def pack(slot, generation):
    def center(value, radix):
        return (value + radix // 2) % radix - radix // 2
    return center(slot, 531441) + 531441 * center(generation, 14348907)


@dataclass(frozen=True)
class Ref:
    word: int = 0
    ctx: int = -1
    slot: int = 0
    gen: int = 0
    token: int = 0


@dataclass(frozen=True)
class Pin:
    ctx: int
    bid: int
    serial: int


class Model:
    def __init__(self, ctx, seed):
        self.ctx = ctx
        self.mem = [0] * CAPACITY
        self.gen = [0] * SLOTS
        self.gen[0] = seed
        self.slots = [None] * SLOTS
        self.objects = {}
        self.serial = 0
        self.reclaimed = 0

    def next_id(self):
        self.serial += 1
        return self.serial

    def resolve(self, ref):
        if ref.ctx != self.ctx or not 1 <= ref.slot <= SLOTS:
            return None
        slot = self.slots[ref.slot - 1]
        if slot is None or self.gen[ref.slot - 1] != ref.gen:
            return None
        bid, tokens = slot
        if ref.word != pack(ref.slot, ref.gen) or (ref.token and ref.token not in tokens):
            return None
        return bid, tokens

    def pin_obj(self, pin):
        if pin is None or pin.ctx != self.ctx:
            return None
        obj = self.objects.get(pin.bid)
        return obj if obj and pin.serial in obj["pins"] else None

    def within(self, base, size):
        return 0 <= base and base + size <= CAPACITY

    def free(self, base, size, except_id=None):
        return all(bid == except_id or base + size <= obj["base"] or
                   obj["base"] + obj["size"] <= base for bid, obj in self.objects.items())

    def allocate(self, base, size):
        if not self.within(base, size):
            return "ObjectBounds", Ref()
        free = [i for i in range(SLOTS) if self.slots[i] is None and self.gen[i] < MAX_GEN]
        if not free:
            return "HandleLimitExceeded", Ref()
        if not self.free(base, size):
            return "MemoryLimitExceeded", Ref()
        i = free[0]
        bid, token = self.next_id(), self.next_id()
        self.gen[i] += 1
        self.objects[bid] = {"base": base, "size": size, "slot": i, "pins": set()}
        self.slots[i] = (bid, {token})
        return OK, Ref(pack(i + 1, self.gen[i]), self.ctx, i + 1, self.gen[i], token)

    def reclaim(self, bid):
        obj = self.objects[bid]
        if obj["slot"] is None and not obj["pins"]:
            self.mem[obj["base"]:obj["base"] + obj["size"]] = [0] * obj["size"]
            del self.objects[bid]
            self.reclaimed += 1

    def state(self):
        active = sum(slot is not None for slot in self.slots)
        owners = sum(len(slot[1]) for slot in self.slots if slot is not None)
        retired = sum(slot is None and g == MAX_GEN for slot, g in zip(self.slots, self.gen))
        size = sum(obj["size"] for obj in self.objects.values())
        pins = sum(len(obj["pins"]) for obj in self.objects.values())
        parts = [active, owners, retired, SLOTS-active-retired, len(self.objects), size,
                 pins, sum(v != 0 for v in self.mem), self.reclaimed]
        data = []
        for obj in sorted(self.objects.values(), key=lambda o: o["base"]):
            base, count, slot = obj["base"], obj["size"], obj["slot"]
            own = 0 if slot is None else len(self.slots[slot][1])
            payload = ",".join(map(str, self.mem[base:base+count]))
            data.append(f'{base}:{count}:{own}:{len(obj["pins"])}:{payload}')
        return ",".join(map(str, parts)) + "|" + ";".join(data)

    def perform(self, op, ref, pin, arg, length, value):
        result, newpin, observed, clear = Ref(), None, 0, False
        if op == "alloc":
            status, result = self.allocate(arg, length)
        elif op == "numeric":
            status, result = OK, Ref(ref.word)
        elif op in ("unpin", "pread", "pwrite"):
            obj = self.pin_obj(pin)
            if obj is None:
                status = BAD
            elif op == "unpin":
                obj["pins"].remove(pin.serial)
                self.reclaim(pin.bid)
                status = OK
            elif not 0 <= arg < obj["size"]:
                status = "ObjectBounds"
            elif op == "pread":
                status, observed = OK, self.mem[obj["base"] + arg]
            else:
                status = OK
                self.mem[obj["base"] + arg] = value
        elif (entry := self.resolve(ref)) is None:
            status = BAD
        else:
            bid, tokens = entry
            obj = self.objects[bid]
            status = OK
            if op == "borrow":
                result = Ref(ref.word, ref.ctx, ref.slot, ref.gen)
            elif op == "retain":
                if len(tokens) == OWNERS:
                    status = "ReferenceOverflow"
                else:
                    token = self.next_id()
                    tokens.add(token)
                    result = Ref(ref.word, ref.ctx, ref.slot, ref.gen, token)
            elif op == "release":
                if not ref.token:
                    status = "OwnershipViolation"
                else:
                    tokens.remove(ref.token)
                    clear = True
                    if not tokens:
                        self.slots[ref.slot - 1] = None
                        obj["slot"] = None
                        observed = obj["base"] + 1  # final local descriptor
                        self.reclaim(bid)
            elif op == "pin":
                if sum(len(o["pins"]) for o in self.objects.values()) == PINS:
                    status = "ReferenceOverflow"
                else:
                    serial = self.next_id()
                    obj["pins"].add(serial)
                    newpin = Pin(self.ctx, bid, serial)
                    observed = 1
            elif op == "relocate":
                base, size = obj["base"], obj["size"]
                if not self.within(arg, size):
                    status = "ObjectBounds"
                elif obj["pins"]:
                    status = "ObjectBusy"
                elif not self.free(arg, size, bid):
                    status = "MemoryLimitExceeded"
                else:
                    staged = self.mem[base:base+size]
                    self.mem[base:base+size] = [0] * size
                    self.mem[arg:arg+size] = staged
                    obj["base"] = arg
            elif op in ("read", "write"):
                if not 0 <= arg < obj["size"]:
                    status = "ObjectBounds"
                elif op == "read":
                    observed = self.mem[obj["base"] + arg]
                else:
                    self.mem[obj["base"] + arg] = value
            else:
                raise AssertionError(op)
        if op in ("alloc", "numeric", "borrow", "retain"):
            observed = result.word
        return status, result, newpin, observed, clear


def rows():
    rng = Random(SEED)
    for scenario in range(SCENARIOS):
        seed = MAX_GEN - 2 if scenario % 2 else 0
        models = [Model(i, seed) for i in range(2)]
        refs, pins = [Ref()], [None]
        # First mandatory prefix: write, overlap move, two pins, pin-blocked
        # relocation, stale local alias, foreign pin, final reclamation/reuse.
        prefix = [
            (0, "alloc", 0, 0, 2, 4, 0), (0, "write", 1, 0, 0, 1, 11),
            (0, "relocate", 1, 0, 4, 1, 0), (0, "borrow", 1, 0, 0, 1, 0),
            (0, "pin", 1, 0, 0, 1, 0), (0, "pin", 2, 0, 0, 1, 0),
            (0, "relocate", 2, 0, 0, 1, 0), (0, "release", 1, 0, 0, 1, 0),
            (0, "read", 2, 0, 0, 1, 0), (1, "pread", 0, 1, 0, 1, 0),
            (0, "alloc", 0, 0, 4, 1, 0), (0, "pread", 0, 1, 0, 1, 0),
            (0, "unpin", 0, 1, 0, 1, 0), (0, "unpin", 0, 2, 0, 1, 0),
            (0, "alloc", 0, 0, 4, 4, 0), (0, "read", 4, 0, 0, 1, 0),
        ]
        for step in range(STEPS):
            if step < len(prefix):
                ctx, op, ri, pi, arg, size, val = prefix[step]
            else:
                ctx = rng.randrange(2)
                op = rng.choice(["alloc"]*4 + ["release", "borrow", "retain", "pin", "unpin",
                    "pread", "pwrite", "read", "write", "relocate"]*2 + ["numeric"])
                good_r = [i for i,r in enumerate(refs) if models[ctx].resolve(r) is not None]
                good_p = [i for i,p in enumerate(pins) if models[ctx].pin_obj(p) is not None]
                ri = rng.choice(good_r) if good_r and rng.random() < .8 else rng.randrange(len(refs))
                pi = rng.choice(good_p) if good_p and rng.random() < .8 else rng.randrange(len(pins))
                arg = rng.randrange(25) if op in ("alloc", "relocate") else rng.randrange(-1, 7)
                size = rng.randrange(1, 7)
                val = rng.choice([0, 1, -1, 19, -42, MAX_WORD, -MAX_WORD])
            status, result, newpin, observed, clear = models[ctx].perform(op, refs[ri], pins[pi], arg, size, val)
            if clear:
                refs[ri] = Ref()
            if op in ("alloc", "numeric", "borrow", "retain"):
                refs.append(result)
            if op == "pin":
                pins.append(newpin)
            yield (scenario, step, seed, ctx, op, ri, pi, arg, size, val, status, observed,
                   models[0].state(), models[1].state())


if __name__ == "__main__":
    for row in rows():
        print(*row, sep="\t")
