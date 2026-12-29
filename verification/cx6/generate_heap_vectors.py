"""Deterministic direct-heap replay fixture (not SYS 13 or source replay).

The expected SHA-256 covers both raw scalar result words per element,
logical size, capacity, counts, root/backing topology and resident/mapped
pages after each operation. Identities are named by their first sorted root
instead of relying on the production handle-allocation order.
"""
import hashlib
import random

from model import COMPLEX, COMPLEXP, FloatValue, HeapModel, Reject

SEED = 20261228
SCENARIOS = 32
STEPS = 24
WORDS = 12 * 729


def digest(heap, t, signed_tag=False):
    names = sorted(heap.names)
    output = [f"{len(heap.allocations)}|{heap.live_words}|{len(heap.page_owners)}|{len(heap.resident_pages)}\n"]
    for name in names:
        identity = heap.array_identity(name)
        backing = heap.backing_handle(name)
        first_id = next(n for n in names if heap.array_identity(n) == identity)
        first_backing = next(n for n in names if heap.backing_handle(n) == backing)
        length, capacity = heap.length_capacity(name)
        output.append(f"{name}|{first_id}|{first_backing}|{heap.identity_refcount(name)}|"
                      f"{heap.backing_owner_count(name)}|{length}|{capacity}|")
        if signed_tag:
            output.append(f"{heap._header_int(backing, 3)}|")
        for index in range(length):
            real, imag = heap.load_pair(name, index, t.tag)
            output.append(f"{real},{imag};")
        output.append("\n")
    return hashlib.sha256("".join(output).encode("ascii")).hexdigest()


def main():
    rng = random.Random(SEED)
    # Header: case, format tag, op, root, target, A, B, C, expected trap, digest.
    print("case\ttag\top\troot\ttarget\ta\tb\tc\ttrap\tsha256")
    for scenario in range(SCENARIOS):
        t = (COMPLEX, COMPLEXP)[scenario % 2]
        p, e = t.parameter
        z = t.zero()[0]
        values = [z, FloatValue.finite(p, e, 1, z.exponent),
                  FloatValue.finite(p, e, -1, z.exponent),
                  FloatValue.finite(p, e, 3**(p-1), 0),
                  FloatValue.infinity(p, e, 1), FloatValue.infinity(p, e, -1),
                  FloatValue.nan(p, e)]
        heap = HeapModel(logical_words=WORDS, page_words=729, physical_frames=729, identifier_count=256)
        length = rng.randrange(1, 6)
        capacity = rng.choice((length, length + 3, 370, 750))
        fixed = scenario % 3 == 0

        def emit(op, root, target="-", a=0, b=0, c=0):
            before = heap.fingerprint()
            trap = "-"
            try:
                if op == "create":
                    heap.create_array(root, t, [t.zero()]*a, capacity=b, fixed=bool(c))
                elif op == "store":
                    heap.store_pair(root, a, t.tag, (b, c))
                elif op == "wrong":
                    heap.store_pair(root, a, 33 if t.tag == 32 else 32, (b, c))
                elif op == "snapshot":
                    heap.snapshot(target, root)
                elif op == "alias":
                    heap.alias(target, root)
                elif op == "release":
                    heap.release(root)
                else:
                    raise AssertionError(op)
            except Reject as error:
                assert heap.fingerprint() == before
                trap = {"bounds": "IndexOutOfBounds", "type_mismatch": "BufferTypeMismatch",
                        "invalid_float_encoding": "InvalidFloatEncoding"}[error.reason]
            heap.check_invariants()
            print(scenario, t.tag, op, root, target, a, b, c, trap, digest(heap, t), sep="\t")

        emit("create", "a", a=length, b=capacity, c=int(fixed))
        for step in range(STEPS):
            name = rng.choice(sorted(heap.names))
            target = f"n{step:02d}"
            op = rng.randrange(7)
            index = rng.randrange(length)
            real, imag = t.to_scalar_words((rng.choice(values), rng.choice(values)))
            if op == 0 and len(heap.names) < 5:
                emit("alias", name, target)
            elif op == 1 and len(heap.names) < 5:
                emit("snapshot", name, target)
            elif op == 2 and len(heap.names) > 1:
                emit("release", name)
            elif op == 3:
                emit("store", name, a=index, b=real, c=0)
            elif op == 4:
                emit("wrong", name, a=index, b=real, c=imag)
            elif op == 5:
                emit("store", name, a=length, b=real, c=imag)
            else:
                emit("store", name, a=index, b=real, c=imag)
        for name in sorted(heap.names):
            emit("release", name)
        assert heap.live_words == 0 and not heap.resident_pages


if __name__ == "__main__":
    main()
