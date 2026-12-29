"""CX6C direct-heap replay and CX6D guest-call replay; both formats."""
import random

from generate_heap_vectors import digest, WORDS
from model import COMPLEX, COMPLEXP, FloatValue, Reject
from mutation_model import MutationHeapModel, RESOURCE

SEED = 20261229
CASES = 24
STEPS = 28


def main(guest=False):
    rng = random.Random(SEED + int(guest))
    print("case\ttag\top\troot\tother\ttarget\ta\tb\tc\ttrap\tpop_real\tpop_imag\tsha256")
    for case in range(CASES):
        t = (COMPLEX, COMPLEXP)[case % 2]
        p, e = t.parameter
        z = t.zero()[0]
        values = [z, FloatValue.finite(p, e, 1, z.exponent),
                  FloatValue.finite(p, e, -1, z.exponent),
                  FloatValue.finite(p, e, 3**(p-1), 0),
                  FloatValue.infinity(p, e, 1), FloatValue.infinity(p, e, -1),
                  FloatValue.nan(p, e)]
        heap = MutationHeapModel(logical_words=WORDS, page_words=729, physical_frames=729, identifier_count=256)

        def pair():
            return t.to_scalar_words((rng.choice(values), rng.choice(values)))

        def emit(op, root, other="-", target="-", a=0, b=0, c=0):
            before = heap.fingerprint()
            trap = "-"
            result_real, result_imag = 0, 0
            try:
                if op == "create":
                    heap.create_array(root, t, [t.zero()] * a, capacity=b, fixed=bool(c))
                elif op in ("store", "wrong"):
                    heap.store_pair(root, a, t.tag if op == "store" else 65-t.tag, (b, c))
                elif op in ("load", "wrongload"):
                    result_real, result_imag = heap.load_pair(root, a, t.tag if op == "load" else 65-t.tag)
                elif op == "info":
                    result_real, result_imag = heap.length_capacity(root)
                elif op in ("append", "push", "adaptive"):
                    policy = {"append": 0, "push": "exact", "adaptive": -1}[op]
                    heap.push_pair(root, t.tag, (b, c), policy)
                elif op == "pop":
                    result_real, result_imag = heap.pop_pair(root, t.tag)
                elif op == "reserve":
                    heap.reserve(root, a, t.tag)
                elif op == "bulk":
                    heap.push_many_pairs(root, other, t.tag, a)
                elif op == "popmany":
                    heap.pop_many(root, target, a)
                elif op in ("copy", "deepcopy"):
                    heap.copy(root, target)
                elif op == "slice":
                    heap.slice(root, target, a, b)
                elif op == "concat":
                    heap.concat(root, other, target)
                elif op == "clear":
                    heap.clear(root, t.tag)
                elif op == "shrink":
                    heap.shrink(root, t.tag)
                elif op == "snapshot":
                    heap.snapshot(target, root)
                elif op == "alias":
                    heap.alias(target, root)
                elif op == "release":
                    heap.release(root)
                else:
                    raise AssertionError(op)
            except Reject as error:
                assert heap.fingerprint() == before, (case, op, error)
                trap = ("MemoryLimitExceeded" if error.reason in RESOURCE else
                        {"bounds": "IndexOutOfBounds", "invalid_range": "IndexOutOfBounds",
                         "type_mismatch": "BufferTypeMismatch", "invalid_policy": "InvalidSystemCall",
                         "invalid_allocation_size": "InvalidAllocationSize",
                         "arithmetic_overflow": "MemoryLimitExceeded",
                         "invalid_float_encoding": "InvalidFloatEncoding"}[error.reason])
            heap.check_invariants()
            print(case, t.tag, op, root, other, target, a, b, c, trap,
                  result_real, result_imag, digest(heap, t, signed_tag=True), sep="\t")

        # Every scenario exercises capacity policy, sharing, self-bulk and
        # newly independent result identities before random interleavings.
        emit("create", "a", a=2, b=2+case%3, c=int(case%4<2))
        emit("create", "b", a=1, b=1)
        r, i = pair()
        emit("store", "a", a=1, b=r, c=i)
        r, i = pair()
        emit("store", "b", a=0, b=r, c=i)
        emit("snapshot", "a", target="snap")
        emit("alias", "a", target="alias")
        emit("reserve", "a", a=5)
        emit("bulk", "a", other="b", a=-1)
        emit("popmany", "a", target="suffix", a=1)
        emit("copy", "snap", target="independent")
        emit("concat", "suffix", other="b", target="joined")
        emit("slice", "joined", target="slice", a=0, b=1)
        emit("bulk", "b", other="b", a=3)
        if guest:
            emit("info", "a")
            emit("load", "a", a=0)
            emit("wrongload", "a", a=0)
            emit("wrong", "a", a=0, b=r, c=i)
            emit("deepcopy", "joined", target="deep")
            emit("release", "deep")
            emit("append", "a", b=r, c=i)
            emit("adaptive", "b", b=r, c=i)
            emit("pop", "b")
        else:
            emit("clear", "joined")
            emit("shrink", "joined")
        for name in ("snap", "alias", "independent", "joined", "suffix", "slice"):
            emit("release", name)

        for step in range(STEPS):
            names = sorted(heap.names)
            name = rng.choice(names)
            other = rng.choice(names)
            length, capacity = heap.length_capacity(name)
            op = rng.choice(("reserve", "append", "adaptive", "pop", "bulk",
                             "popmany", "copy", "deepcopy", "slice", "concat", "info", "load",
                             "snapshot", "alias", "release", "store") if guest else
                            ("reserve", "append", "push", "adaptive", "pop", "bulk",
                             "popmany", "copy", "slice", "concat", "clear", "shrink",
                             "snapshot", "alias", "release", "store"))
            target = f"n{step:02d}"
            if op in ("popmany", "copy", "deepcopy", "slice", "concat", "snapshot", "alias") and len(names) >= 7:
                op = "release"
            if op == "release" and len(names) == 1:
                op = "pop"
            if op in ("push", "append", "adaptive", "store"):
                r, i = pair()
                if step % 7 == 0:
                    i = 0  # invalid raw scalar, not canonical F27 zero
                emit(op, name, a=rng.randrange(length+1), b=r, c=i)
            elif op == "reserve":
                emit(op, name, a=rng.choice((-1, length, capacity, capacity+3, 370)))
            elif op == "bulk":
                # Limit repeated self-append lengths for compact digests.
                if length + heap.length_capacity(other)[0] > 32:
                    emit("pop", name) if guest else emit("clear", name)
                else:
                    emit(op, name, other=other, a=rng.choice((-1, 0, 1, 2, 3, 4)))
            elif op == "popmany":
                emit(op, name, target=target, a=rng.randrange(length+2))
            elif op == "slice":
                start = rng.randrange(length+1)
                emit(op, name, target=target, a=start, b=rng.randrange(length-start+2))
            elif op == "concat":
                if length + heap.length_capacity(other)[0] > 32:
                    emit("pop", name) if guest else emit("clear", name)
                else:
                    emit(op, name, other=other, target=target)
            elif op in ("copy", "deepcopy", "snapshot", "alias"):
                emit(op, name, target=target)
            elif op == "load":
                emit(op, name, a=rng.randrange(length+1))
            else:
                emit(op, name)
        for name in sorted(heap.names):
            emit("release", name)
        assert heap.live_words == 0 and not heap.resident_pages


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--guest", action="store_true")
    main(parser.parse_args().guest)
