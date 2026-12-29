"""Independent CX6F source oracle, no production types or VM code.

Lists implement values; Python list identity models mutable source aliases only
in the explicitly selected profile. Pairs use exact small integer arithmetic.
"""
import json
from random import Random

SEED = 20261231
FORMATS = ("complex", "complexp")
PROFILES = (False, True)


def add(a, b):
    return a[0] + b[0], a[1] + b[1]


def mul(a, b):
    return a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0]


def generate():
    rng = Random(SEED)
    cases = []
    for typ in FORMATS:
        for identity in PROFILES:
            for trial in range(6):
                def pair():
                    return rng.randint(-9, 9), rng.randint(-9, 9)

                def lit(z):
                    return f"{typ}({z[0]}, {z[1]})"

                initial = [pair(), pair()]
                arrays = {"a": list(initial)}
                arrays["b"] = arrays["a"] if identity else list(initial)
                arrays["saved"] = list(initial)
                arrays["c"] = list(initial)
                lines = [
                    f"func twist(items: [{typ}]) -> [{typ}] {{",
                    f"  var out: [{typ}] = items",
                    "  out[0] = out[0].conjugate()",
                    f"  out.push({lit((2, -3))})",
                    "  return out",
                    "}",
                    f"func main() -> {typ} {{",
                    f"  var a: [{typ}] = [{', '.join(map(lit, initial))}]",
                    f"  var b: [{typ}] = a",
                    f"  let saved: [{typ}] = a",
                    f"  var c: [{typ}] := a",
                    f"  var sum: {typ} = 0",
                ]
                total = (0, 0)
                actions = []
                checks = 0

                def guard(expression):
                    nonlocal checks
                    checks += 1
                    lines.append(f"  if {expression} {{ return {lit((-9999, checks))} }}")

                def check(name, full=False):
                    arr = arrays[name]
                    guard(f"{name}.count != {len(arr)}")
                    if arr:
                        indexes = range(len(arr)) if full else {0, len(arr)-1}
                        for i in sorted(indexes):
                            guard(f"{name}[{i}] != {lit(arr[i])}")

                def emit(operation, line):
                    actions.append(operation)
                    lines.append("  " + line)

                # Mandatory operation coverage in every positive case.
                z = pair()
                emit("store", f"b[0] = {lit(z)}")
                arrays["b"][0] = z
                check("a"); check("saved")
                emit("self_append", "a.push(a)")
                arrays["a"].extend(list(arrays["a"]))
                check("b")
                emit("pop_many", f"let suffix: [{typ}] = a.pop(2)")
                arrays["suffix"] = arrays["a"][-2:]
                del arrays["a"][-2:]
                check("suffix", True); check("a")
                emit("concat_slice", "c = a.slice(0, 1) + suffix")
                arrays["c"] = arrays["a"][:1] + arrays["suffix"]
                emit("function_boundary", "c = twist(c)")
                (r, i) = arrays["c"][0]
                arrays["c"] = [(r, -i)] + arrays["c"][1:] + [(2, -3)]
                check("c")
                emit("snapshot" if identity else "copy", "b ~= c" if identity else "b = c.copy()")
                arrays["b"] = list(arrays["c"])

                for step in range(8):
                    name = rng.choice(("a", "b", "c"))
                    arr = arrays[name]
                    # Keep the generated arithmetic exactly representable and
                    # storage small. Each probe reads the independent model.
                    op = rng.choice(("store", "push", "pop", "alias", "mul", "copy", "slice"))
                    if not arr:
                        op = "push"
                    if op == "push" and len(arr) >= 6:
                        op = "pop"
                    if op == "store":
                        idx, z = rng.randrange(len(arr)), pair()
                        emit(op, f"{name}[{idx}] = {lit(z)}")
                        arr[idx] = z
                    elif op == "mul":
                        idx, z = rng.randrange(len(arr)), (rng.randint(-2, 2), rng.randint(-2, 2))
                        emit(op, f"{name}[{idx}] = {name}[{idx}] * {lit(z)}")
                        arr[idx] = mul(arr[idx], z)
                    elif op == "push":
                        z = pair()
                        emit(op, f"{name}.push({lit(z)})")
                        arr.append(z)
                    elif op == "pop":
                        z = arr.pop()
                        emit(op, f"let p{step}: {typ} = {name}.pop()")
                        guard(f"p{step} != {lit(z)}")
                        lines.append(f"  sum = sum + p{step}")
                        total = add(total, z)
                    elif op in ("alias", "copy"):
                        other = rng.choice(("a", "b", "c", "saved"))
                        if op == "alias":
                            emit(op, f"{name} = {other}")
                            arrays[name] = arrays[other] if identity and other != "saved" else list(arrays[other])
                        else:
                            emit(op, f"{name} = {other}.deepCopy()")
                            arrays[name] = list(arrays[other])
                    else:
                        start = rng.randrange(len(arr)+1)
                        count = rng.randrange(len(arr)-start+1)
                        emit(op, f"{name} = {name}.slice({start}, {count})")
                        arrays[name] = arr[start:start+count]
                    check(name)
                for name in ("a", "b", "c", "saved"):
                    check(name, True)
                    lines.append(f"  for item in {name} {{ sum = sum + item }}")
                    for val in arrays[name]:
                        total = add(total, val)
                lines += ["  return sum", "}"]
                assert max(map(abs, total)) < 9999
                cases.append(dict(name=f"{typ}-{'identity' if identity else 'copy'}-{trial}",
                                  type=typ, identity=identity, source="\n".join(lines)+"\n",
                                  expected=list(total), trap=None, actions=actions, checks=checks))
            for label, source in (
                ("load-oob", f"var a: [{typ}] = [{typ}(1, 2)]\nreturn a[1]"),
                ("empty-pop", f"var a: [{typ}] = []\nreturn a.pop()"),
                ("bad-pop-many", f"var a: [{typ}] = [{typ}(3, -2)]\nlet b: [{typ}] = a.pop(2)\nreturn b[0]"),
                ("negative-index", f"var a: [{typ}] = [{typ}(1, 2)]\nreturn a[-1]"),
            ):
                cases.append(dict(name=f"{typ}-{'identity' if identity else 'copy'}-{label}",
                                  type=typ, identity=identity, source=source+"\n",
                                  expected=None, trap="IndexOutOfBounds", actions=[], checks=0))
    return dict(seed=SEED, cases=cases)


if __name__ == "__main__":
    print(json.dumps(generate(), indent=2, ensure_ascii=True))
