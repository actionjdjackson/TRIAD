"""Compare the same create/release guest across the three M1 runner modes."""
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


# Build and execute the create/release probe, then compare halt status and modeled handle counters.
# Uses a temporary image and the Release runner; raises on mismatch.
def check():
    root = Path(__file__).resolve().parents[2]
    runner = root / "tools/TernaryVm.M1/bin/Release/net10.0/TernaryVm.M1.dll"
    service = trits(24 - 13, 3) + trits(4, 2) + "+" + "0" * 21
    halt = trits(1 - 13, 3) + "0" * 24
    code = [li(0, 27), li(2, 1), li(3, 729), li(5, 4378), service,
            li(5, 4380), service, li(0, 42), halt]
    with tempfile.TemporaryDirectory() as folder:
        image = Path(folder) / "handle probe.tvm"
        image.write_text(f"TRIADVM 5\nprofile M1\nentry 0\nwords {len(code)}\n" +
                         "\n".join(code) + "\n", encoding="ascii")

        # Run the image with the supplied CLI options; return stderr lines or
        # raise on a nonzero exit. The caller compares the normalized results.
        def run(*options):
            result = subprocess.run(["dotnet", str(runner), "run", str(image), *options],
                                    capture_output=True, text=True, timeout=30)
            if result.returncode:
                raise RuntimeError(result.stderr)
            return result.stderr.splitlines()

        host = run("--metadata", "host")
        modeled = run("--metadata", "modeled")
        measured = run("--metadata", "modeled", "--profile-metadata")
        if host != ["HALT result=42 steps=9"] or host != modeled or host != measured[:-1]:
            raise AssertionError((host, modeled, measured))
        fields = dict(pair.split("=") for pair in measured[-1].split()[1:])
        # Slot + backing probes, three resolutions, decrement and zero
        # check, two descriptor loads and one pin count at final release.
        expected = {
            "handleChecks": 3,
            "handleReads": 3 + 4 + 3 * 3 + 2 + 2 * 3 + 1,
            "handleWrites": 3 + 4 + 1 + 2 + 4,
            "handlePeak": 3 + 4,
            "handleReserved": 3 * (3**12 - 1) + 6 * 3**18,
        }
        for name, value in expected.items():
            if int(fields[name]) != value:
                raise AssertionError((name, fields[name], value))
        print(*measured, sep="\n")


if __name__ == "__main__":
    check()
