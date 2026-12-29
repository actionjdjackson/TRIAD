#!/usr/bin/env python3
"""D7E-2 proposed [string] semantics. Standalone model, no runtime changes."""
from collections import Counter
from dataclasses import dataclass
from itertools import product
from random import Random


@dataclass(frozen=True, eq=False)
class Child:
    text: str


EMPTY = Child("")
OPS = ("=", "~=", ":=", "::=")


@dataclass(eq=False)
class Storage:
    cells: list[Child]
    capacity: int


@dataclass(eq=False)
class Identity:
    storage: Storage


class Model:
    """Names point to identities. Only distinct identities force detachment."""

    def __init__(self):
        self.names = {}
        self.frozen = set()
        self.events = Counter()

    def writable(self, name):
        if name in self.frozen:
            raise PermissionError(name)

    def create(self, name, cells, frozen=False):
        if name in self.names:
            raise ValueError(name)
        self.names[name] = Identity(Storage(list(cells), len(cells)))
        if frozen:
            self.frozen.add(name)

    def bind(self, dst, op, src, frozen=False):
        self.writable(dst)
        if frozen and dst in self.names:
            raise ValueError(dst)
        old = self.names[src]
        store = old.storage
        if op == "=" and not frozen and src not in self.frozen:
            result = old
        elif op in ("=", "~="):
            result = Identity(store)
        elif op == ":=":
            result = Identity(Storage(store.cells.copy(), store.capacity))
        elif op == "::=":
            clones = {EMPTY: EMPTY}
            for item in store.cells:
                if item not in clones:
                    clones[item] = Child(item.text)
            result = Identity(Storage([clones[x] for x in store.cells], store.capacity))
        else:
            raise ValueError(op)
        self.names[dst] = result
        if frozen:
            self.frozen.add(dst)

    def read(self, name):
        return tuple(x.text for x in self.names[name].storage.cells)

    def mutate(self, name, op, arg, fail=False):
        self.writable(name)
        root = self.names[name]
        store = root.storage
        cells = store.cells
        # Prepare everything before publishing. Temporary lists are model scratch.
        result = None
        if op == "set":
            i, item = arg
            if not 0 <= i < len(cells):
                raise IndexError(i)
            updated = cells.copy()
            updated[i] = item
        elif op == "push":
            updated = cells + [arg]
        elif op == "append":
            incoming = self.names[arg].storage.cells
            if not incoming:
                return None
            updated = cells + incoming
        elif op in ("pop", "suffix"):
            n = 1 if op == "pop" else arg
            if not 0 <= n <= len(cells):
                raise IndexError(n)
            if n == 0:
                return ()
            result = cells[-1].text if op == "pop" else tuple(x.text for x in cells[-n:])
            updated = cells[:-n]
        else:
            raise ValueError(op)
        shared = any(x is not root and x.storage is store for x in self.names.values())
        grow = len(updated) > store.capacity
        if shared or grow:
            if fail:
                raise MemoryError("injected replacement failure")
            root.storage = Storage(updated, max(len(updated), store.capacity))
            self.events["detach" if shared else "grow"] += 1
        else:
            cells[:] = updated
            self.events["in_place"] += 1
        return result


class Oracle:
    """Eager values with explicit alias sets. No storage identity or capacity."""

    def __init__(self):
        self.values = {}
        self.links = {}
        self.frozen = set()

    def bind(self, dst, op, src, frozen=False):
        if dst in self.frozen:
            raise PermissionError(dst)
        value = self.values[src]
        aliases = set(self.links[src]) if op == "=" and src not in self.frozen and not frozen else set()
        for group in self.links.values():
            group.discard(dst)
        aliases.add(dst)
        for name in aliases:
            self.links[name] = aliases.copy()
        self.values[dst] = value
        if frozen:
            self.frozen.add(dst)

    def mutate(self, name, op, arg):
        if name in self.frozen:
            raise PermissionError(name)
        data = list(self.values[name])
        result = None
        if op == "set":
            i, item = arg
            if i < 0:
                raise IndexError(i)
            data[i] = item.text
        elif op == "push":
            data.append(arg.text)
        elif op == "append":
            data.extend(self.values[arg])
        elif op == "pop":
            result = data.pop()
        elif op == "suffix":
            if arg < 0 or arg > len(data):
                raise IndexError(arg)
            result = tuple(reversed([data.pop() for _ in range(arg)]))
        else:
            raise ValueError(op)
        for alias in self.links[name]:
            self.values[alias] = tuple(data)
        return result


def initial():
    model, oracle = Model(), Oracle()
    x = Child("A")
    model.create("a", [x, x, Child("A"), EMPTY])
    oracle.values["a"] = ("A", "A", "A", "")
    oracle.links["a"] = {"a"}
    return model, oracle


def outcome(action, *args):
    try:
        return action(*args)
    except (PermissionError, IndexError, MemoryError) as exc:
        return type(exc)


def check(model, oracle):
    assert model.names.keys() == oracle.values.keys()
    assert model.frozen == oracle.frozen
    for name, identity in model.names.items():
        assert model.read(name) == oracle.values[name]
        assert {n for n, x in model.names.items() if x is identity} == oracle.links[name]
        assert len(identity.storage.cells) <= identity.storage.capacity


def cases():
    m, _ = initial()
    m.bind("b", "=", "a")
    m.bind("c", "~=", "a")
    m.bind("d", ":=", "a")
    m.bind("e", "::=", "a")
    a, b, c, d, e = (m.names[n] for n in "abcde")
    assert a is b and a is not c and a.storage is c.storage
    assert d.storage is not a.storage and d.storage.cells == a.storage.cells
    x, y, z, empty = e.storage.cells
    assert x is y and x is not z and empty is EMPTY
    assert {x, z}.isdisjoint(a.storage.cells)
    old = a.storage
    assert m.mutate("a", "suffix", 0) == ()
    assert outcome(m.mutate, "b", "set", (-1, x)) is IndexError
    assert outcome(m.mutate, "b", "append", "a", True) is MemoryError
    assert a.storage is old and c.storage is old and not m.events
    assert m.read("a") == m.read("c") == ("A", "A", "A", "")
    assert outcome(m.mutate, "b", "set", (0, Child("B")), True) is MemoryError
    assert a.storage is old and m.read("b")[0] == "A"
    m.mutate("b", "set", (0, Child("B")))
    assert m.read("a")[0] == m.read("b")[0] == "B" and m.read("c")[0] == "A"
    assert m.events == {"detach": 1}
    m.mutate("a", "append", "b")
    assert m.read("b") == ("B", "A", "A", "") * 2
    assert m.events == {"detach": 1, "grow": 1}
    m.bind("b", "~=", "b")
    m.mutate("b", "pop", None)
    assert len(m.read("a")) == 8 and len(m.read("b")) == 7
    m.bind("b", "=", "a")
    m.bind("snap", "~=", "b")
    del m.names["snap"]
    before = a.storage
    m.mutate("b", "pop", None)
    assert a.storage is before and len(m.read("a")) == 7
    m.bind("saved", "=", "a", True)
    m.bind("edit", "=", "saved")
    m.mutate("edit", "push", Child("Z"))
    m.mutate("a", "suffix", 7)
    assert m.read("a") == m.read("b") == ()
    assert len(m.read("saved")) == 7 and m.read("edit")[-1] == "Z"
    assert outcome(m.bind, "saved", "=", "a") is PermissionError
    assert outcome(m.mutate, "saved", "pop", None) is PermissionError
    m.bind("a", "=", "edit")
    assert m.read("b") == () and m.names["a"] is m.names["edit"]


def matrix():
    count = 0
    for src_let, dst_let, op, writer in product((False, True), (False, True), OPS, "ab"):
        m, o = initial()
        if src_let:
            m.frozen.add("a")
            o.frozen.add("a")
        for engine in m, o:
            engine.bind("b", op, "a", dst_let)
        a, b = m.names.values()
        alias = op == "=" and not (src_let or dst_let)
        assert (a is b) == alias
        assert (a.storage is b.storage) == (op in ("=", "~="))
        args = (writer, "set", (0, Child("B")))
        expected = PermissionError if writer in m.frozen else None
        assert outcome(m.mutate, *args) == outcome(o.mutate, *args) == expected
        check(m, o)
        other = "a" if writer == "b" else "b"
        assert m.read(other)[0] == ("B" if alias else "A")
        assert m.events["detach"] == int(expected is None and not alias and op in ("=", "~="))
        count += 1
    return count


def differential():
    rng = Random(71202)
    totals = Counter()
    trials, steps = 1000, 100
    for trial in range(trials):
        m, o = initial()
        for engine in m, o:
            engine.bind("b", "=", "a")
            engine.bind("c", "~=", "a")
            engine.bind("fixed", "=", "b", True)
            engine.bind("d", "=", "fixed")
        check(m, o)
        names = list(m.names)
        for step in range(steps):
            dst, src = rng.choices(names, k=2)
            op = rng.choice((*OPS, "set", "push", "append", "pop", "suffix"))
            size = len(o.values[dst])
            if op == "append" and size + len(o.values[src]) > 64:
                op = "pop"
            if op in OPS:
                action, arg = "bind", src
            else:
                action = "mutate"
                item = rng.choice([EMPTY, Child("A"), Child("😀"), Child("世界")])
                arg = {"set": (rng.randint(-1, size), item), "push": item,
                       "append": src, "pop": None, "suffix": rng.randint(-1, size + 1)}[op]
            args = (dst, op, arg)
            try:
                actual = outcome(getattr(m, action), *args)
                expected = outcome(getattr(o, action), *args)
                assert actual == expected
                check(m, o)
            except AssertionError as exc:
                raise AssertionError((trial, step, args)) from exc
            totals["rejected" if isinstance(actual, type) else "accepted"] += 1
        totals.update(m.events)
    assert totals["accepted"] + totals["rejected"] == trials * steps
    return totals


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Run without -O so the checks execute.")
    cases()
    print("alias, identity, topology, failure and lifetime checks passed")
    print("assignment matrix:", matrix())
    print("differential:", dict(sorted(differential().items())))
