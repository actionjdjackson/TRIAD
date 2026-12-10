#!/usr/bin/env python3
"""Issue #4 experiments, NOT TIR buffer lowering. Requires the pinned R2R simulator."""
import argparse
import hashlib
import json
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PIN = "b83a384804da7fd30cb35410a6a7a9adeec8a78a"
ARENA = 65536
SPILL = 2032
CONTROL = 16
FRAME = ARENA + SPILL + CONTROL


def profile(cells, allocations):
    if cells < 0 or allocations < 0 or cells + allocations > ARENA // 4:
        raise ValueError("Unsupported budget profile: nonnegative cells + allocations must be <= 16384")


def expected(ops, cells, allocations):
    """Independent logical-buffer oracle; no target addresses or byte layout."""
    buffers = {}
    result = 0
    for op in ops:
        kind, *a = op
        if kind == "alloc":
            name, count = a
            if count < 0:
                return 8, 0
            if allocations == 0 or count > cells:
                return 9, 0
            buffers[name] = [0] * count
            cells -= count
            allocations -= 1
        elif kind == "alias":
            buffers[a[0]] = buffers[a[1]]
        elif kind in ("load", "store"):
            name, index = a[:2]
            if index < 0 or index >= len(buffers[name]):
                return 10, 0
            if kind == "load":
                result = buffers[name][index]
            else:
                buffers[name][index] = a[2]
        elif kind == "length":
            name, maximum = a
            result = len(buffers[name])
            if result > maximum:
                return 1, 0
        else:
            raise ValueError(kind)
    return 0, result


def cases():
    yield "zero-and-alias", 8, 4, [
        ("alloc", "a", 3), ("load", "a", 2), ("alias", "b", "a"),
        ("store", "b", 1, -581130733), ("load", "a", 1)]
    yield "allocation-isolation", 8, 4, [
        ("alloc", "a", 2), ("store", "a", 0, 17),
        ("alloc", "b", 2), ("store", "b", 0, 29), ("load", "a", 0)]
    for value in [-(3**19-1)//2, -1, 0, 1, (3**19-1)//2]:
        yield f"signed-{value}", 3, 1, [
            ("alloc", "a", 3), ("store", "a", 0, value),
            ("store", "a", 1, -value), ("store", "a", 2, value), ("load", "a", 0)]
    yield "zero-length-distinct-headers", 0, 2, [
        ("alloc", "a", 0), ("alloc", "b", 0), ("length", "a", 1)]
    yield "arena-last-word", 16383, 1, [
        ("alloc", "a", 16383), ("load", "a", 16382),
        ("store", "a", 16382, -581130733), ("load", "a", 16382)]
    yield "cell-limit", 1, 2, [("alloc", "a", 1), ("alloc", "b", 1)]
    yield "allocation-limit", 8, 1, [("alloc", "a", 0), ("alloc", "b", 0)]
    yield "zero-budgets", 0, 0, [("alloc", "a", 0)]
    yield "negative-before-budget", 0, 0, [("alloc", "a", -1)]
    yield "large-count-before-scaling", 8, 2, [("alloc", "a", 581130733)]
    for n in [-581130733, -1, 0, 2, 581130733]:
        size = 0 if n == 0 else 2
        yield f"index-{n}", 8, 2, [("alloc", "a", size), ("load", "a", n)]
    yield "store-upper-bound", 8, 2, [("alloc", "a", 2), ("store", "a", 2, 7)]
    yield "length-overflow", 8, 2, [("alloc", "a", 2), ("length", "a", 1)]
    yield "length-exact", 8, 2, [("alloc", "a", 2), ("length", "a", 4)]
    yield "zero-init-all-cells", 8, 2, [("alloc", "a", 8)] + [
        ("load", "a", i) for i in range(8)]


class Assembly:
    def __init__(self, cells, allocations):
        profile(cells, allocations)
        self.lines = []
        self.serial = 0
        self.handles = {}
        self.line(".text", ".align 6", ".globl main", "main:",
                  "li gp, 1", "addi s0, sp, 0", f"li t0, {FRAME}", "sub sp, sp, t0",
                  # The label resolves independently in each translated image.
                  "la t0, imageend", "blt sp, t0, fail",
                  "li t0, 2048", "add s1, sp, t0",
                  f"sw s1, {SPILL}(sp)", f"li t0, {cells}", f"sw t0, {SPILL+4}(sp)",
                  f"li t0, {allocations}", f"sw t0, {SPILL+8}(sp)", f"sw zero, {SPILL+12}(sp)",
                  "li t0, 12345", "sw t0, 0(sp)", f"sw t0, {SPILL-4}(sp)",
                  "li a4, 0", "li a1, 0")
        # Dirty the arena: initialization must be performed by alloc, not the simulator.
        label = self.fresh()
        self.line("addi t0, s1, 0", "li t1, -77", label+":", "sw t1, 0(t0)",
                  "addi t0, t0, 4", f"blt t0, s0, {label}")

    def fresh(self):
        self.serial += 1
        return f"local{self.serial}"

    def line(self, *lines):
        # Keep every conditional branch in RV32I reach.
        inverse = {"blt": "bge", "bge": "blt", "beq": "bne", "bne": "beq"}
        for line in lines:
            parts = line.split(" ", 1)
            if parts[0] in inverse:
                a, b, target = [s.strip() for s in parts[1].split(",")]
                near = self.fresh()
                self.lines += [f"    {inverse[parts[0]]} {a}, {b}, {near}",
                               f"    jal zero, {target}", near+":"]
            else:
                self.lines.append(line if line.startswith(".") or line.endswith(":") else "    "+line)

    def alloc(self, count, dest):
        loop, done = self.fresh(), self.fresh()
        self.line(f"li t0, {count}", "blt t0, zero, invalid",
                  f"lw t1, {SPILL+8}(sp)", "beq t1, zero, exhausted",
                  f"lw t1, {SPILL+4}(sp)", "blt t1, t0, exhausted",
                  # Both budgets passed before multiplying or touching the allocation.
                  "sub t1, t1, t0", f"sw t1, {SPILL+4}(sp)",
                  f"lw t1, {SPILL+8}(sp)", "addi t1, t1, -1", f"sw t1, {SPILL+8}(sp)",
                  f"lw t2, {SPILL}(sp)", f"addi {dest}, t2, 0", "sw t0, 0(t2)",
                  "addi t4, t2, 4", "add t3, t0, t0", "add t3, t3, t3",
                  "add t3, t4, t3", f"sw t3, {SPILL}(sp)",
                  # Independent experiment assertion; budget proof makes this unreachable.
                  "blt s0, t3, fail", loop+":", f"beq t4, t3, {done}",
                  "sw zero, 0(t4)", "addi t4, t4, 4", f"jal zero, {loop}", done+":")

    def op(self, op):
        kind, *a = op
        if kind == "alloc":
            name, count = a
            dest = "s"+str(3+len(self.handles))
            self.handles[name] = dest
            self.alloc(count, dest)
            # Distinct allocations, including empty ones, must have distinct handles.
            for previous in list(self.handles.values())[:-1]:
                self.line(f"beq {dest}, {previous}, fail")
        elif kind == "alias":
            self.handles[a[0]] = self.handles[a[1]]
        elif kind == "length":
            self.line(f"lw a4, 0({self.handles[a[0]]})", f"li t0, {a[1]}", "blt t0, a4, overflow")
        else:
            handle, index = self.handles[a[0]], a[1]
            self.line(f"li t0, {index}", "blt t0, zero, bounds",
                      f"lw t1, 0({handle})", "bge t0, t1, bounds",
                      "add t0, t0, t0", "add t0, t0, t0",
                      f"add t0, {handle}, t0", "addi t0, t0, 4")
            if kind == "load":
                self.line("lw a4, 0(t0)")
            else:
                self.line(f"li t1, {a[2]}", "sw t1, 0(t0)")

    def finish(self, status, result, corrupt=False):
        self.line("jal zero, verify")
        for label, code in [("invalid", 8), ("exhausted", 9), ("bounds", 10), ("overflow", 1)]:
            self.line(label+":", f"li a1, {code}", "li a4, 0", "jal zero, verify")
        self.line("verify:", "lw t0, 0(sp)", "li t1, 12345", "bne t0, t1, fail",
                  f"lw t0, {SPILL-4}(sp)", "bne t0, t1, fail",
                  f"lw t0, {SPILL+12}(sp)", "bne t0, zero, fail",
                  f"lw t0, {SPILL}(sp)", "blt s0, t0, fail", "blt t0, s1, fail",
                  f"li t0, {FRAME}", "add sp, sp, t0", "bne sp, s0, fail",
                  f"li t0, {status}", "bne a1, t0, fail",
                  f"li t0, {result + int(corrupt)}", "bne a4, t0, fail",
                  "jal zero, pass", "fail:", "li a0, 1", "ecall",
                  "pass:", "li a0, 0", "ecall", ".data", "imageend:", ".word 0")
        return "\n".join(self.lines)+"\n"


def loop_case():
    a = Assembly(6, 3)
    a.line("li s7, 0")
    loop = a.fresh()
    a.line(loop+":")
    a.alloc(2, "s4")
    saved = a.fresh()
    a.line(f"bne s7, zero, {saved}", "addi s3, s4, 0", saved+":",
           "addi s7, s7, 1", "sw s7, 4(s4)", "li t0, 3", f"blt s7, t0, {loop}",
           "beq s3, s4, fail", "lw a4, 4(s3)")
    return a.finish(0, 1)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--simulator", type=Path, required=True)
    parser.add_argument("--source", type=Path, default=ROOT/".external/RV32IToREBEL")
    parser.add_argument("--output", type=Path, default=ROOT/"TestResults/buffer-contract")
    args = parser.parse_args()
    revision = subprocess.check_output(["git", "-C", str(args.source), "rev-parse", "HEAD"], text=True).strip()
    dirty = subprocess.check_output(["git", "-C", str(args.source), "status", "--porcelain", "--untracked-files=no"], text=True).strip()
    if revision != PIN or dirty:
        raise SystemExit("Requires the pinned, unmodified R2R source checkout")
    simulator = args.simulator.resolve()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    for cells, allocations in [(-1, 0), (0, -1), (16384, 1), (1000000, 10000)]:
        try:
            profile(cells, allocations)
        except ValueError:
            continue
        raise AssertionError("Invalid profile accepted")
    results = []
    def check(name, assembly, should_pass=True):
        directory = output/name
        directory.mkdir(exist_ok=True)
        path = directory/"experiment.s"
        path.write_text(assembly)
        p = subprocess.run([str(simulator), str(path)], cwd=directory, capture_output=True, text=True, timeout=30)
        text = p.stdout+p.stderr
        (directory/"simulator.log").write_text(text)
        if should_pass:
            assert p.returncode == 0 and "RV32I TEST PASSED" in text and "REBEL-6 TEST PASSED" in text, name+"\n"+text
        else:
            assert p.returncode != 0 and "TEST FAILED" in text, "Corrupted oracle was not rejected"
        results.append({"case": name, "passed": True, "expected_failure": not should_pass})
    for name, cells, allocations, ops in cases():
        a = Assembly(cells, allocations)
        for op in ops:
            a.op(op)
        check(name, a.finish(*expected(ops, cells, allocations)))
    check("repeated-allocation-site", loop_case())
    a = Assembly(1, 1)
    a.op(("alloc", "a", 1))
    a.op(("load", "a", 0))
    check("corrupt-oracle", a.finish(0, 0, corrupt=True), False)
    report = {"scope": "handwritten buffer-contract experiments; not production TIR lowering",
              "source_revision": revision, "simulator_sha256": hashlib.sha256(simulator.read_bytes()).hexdigest(),
              "source_binary_relationship": "caller must build the binary from the pinned source; hash records the tested artifact",
              "arena_units": ARENA, "max_spill_units": SPILL, "control_units": CONTROL,
              "profile_rejections": 4, "results": results}
    (output/"report.json").write_text(json.dumps(report, indent=2)+"\n")
    print(f"Passed {len(results)-1} cases on both simulators; rejected corrupted oracle and 4 invalid profiles.")
    print(output/"report.json")


if __name__ == "__main__":
    main()
