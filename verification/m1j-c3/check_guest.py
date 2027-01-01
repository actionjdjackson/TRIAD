"""Check M1 execution traffic for a normal halt and a pre-fetch budget fault."""
from pathlib import Path
import subprocess
import tempfile


# Encode signed n as exactly width balanced trits, most significant first;
# raise ValueError if the field cannot represent it.
def trits(n, width):
    digits = ""
    for _ in range(width):
        n, digit = divmod(n + 1, 3)
        digits = "-0+"[digit] + digits
    if n:
        raise ValueError("field overflow")
    return digits


# Construct the 27-trit load-immediate instruction for register and value.
def li(register, value):
    return trits(2 - 13, 3) + trits(register - 4, 2) + trits(value, 22)


# Execute the negative-result halt and instruction-budget fault in all metadata modes; verify profiled traffic.
# Uses a temporary image and the Release runner; raises on mismatch.
def check():
    root = Path(__file__).resolve().parents[2]
    runner = root / "tools/TernaryVm.M1/bin/Release/net10.0/TernaryVm.M1.dll"
    halt = trits(1 - 13, 3) + "0" * 24
    with tempfile.TemporaryDirectory() as folder:
        image = Path(folder) / "execution probe.tvm"
        image.write_text(f"TRIADVM 5\nprofile M1\nentry 0\nwords 2\n{li(0, -42)}\n{halt}\n",
                         encoding="ascii")
        # Schedule checks halt, fault and selection. Run and each attempt
        # check selection, halt and fault. A successful admission also reads
        # the two step words again for increment and one PC for fetch.
        gate = 1 + 1 + 3
        admitted = gate + 4 + 2 + 1
        observe = 4 + 4 + 3 + 18 + 1
        common = 5 + gate + admitted + 2 + 1 + 1 + observe
        # Mode, account, PC, budget, selection, step pair, r0 pair.
        live = 2 + 1 + 2 + 1 + 2 + 2
        for budget, status, message, reads, peak in [
            (2**63 - 1, 0, "HALT result=-42 steps=2", common + admitted + 1, live + 1),
            (1, 1, "TRAP VmInstructionLimit at pc=1 steps=1", common + gate + 4 + 1, live + 3),
        ]:
            for mode, profile in [("host", False), ("modeled", False), ("modeled", True)]:
                args = ["dotnet", str(runner), "run", str(image), "--max-steps", str(budget),
                        "--metadata", mode]
                if profile:
                    args.append("--profile-metadata")
                result = subprocess.run(args, capture_output=True, text=True, timeout=30)
                lines = result.stderr.splitlines()
                if result.returncode != status or lines[:1] != [message] or len(lines) != 1 + profile:
                    raise AssertionError((args, result))
                if profile:
                    fields = dict(pair.split("=") for pair in lines[1].split()[1:])
                    # First instruction updates PC. Second updates steps and
                    # halt or writes a three-word fault without charging a step.
                    expected = dict(executionReads=reads, executionWrites=live + 1 + 3,
                                    executionPeak=peak, executionReserved=13 + 18 + 35 + 3**18)
                    for key, n in expected.items():
                        if int(fields[key]) != n:
                            raise AssertionError((key, fields[key], n))
                    print(*lines, sep="\n")


if __name__ == "__main__":
    check()
