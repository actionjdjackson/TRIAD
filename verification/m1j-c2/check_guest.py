"""Compare the same create/publish/acquire/release guest across the three M1 runner modes."""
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


# Execute the shared publish/acquire/release probe and assert identical halt status and sequence/control counters.
# Uses a temporary image and the Release runner; raises on mismatch.
def check():
    root = Path(__file__).resolve().parents[2]
    runner = root / "tools/TernaryVm.M1/bin/Release/net10.0/TernaryVm.M1.dll"
    service = trits(24 - 13, 3) + trits(4, 2) + "+" + "0" * 21
    halt = trits(1 - 13, 3) + "0" * 24
    # Return r3 after releasing the receipt. It holds Acquire's ready bit.
    move = trits(3 - 13, 3) + trits(-4, 2) + trits(3 - 4, 2) + "0" * 20
    code = [li(0, 1), li(2, 729), li(5, 4385), service, li(5, 4390), service,
            li(5, 4391), service, li(5, 4388), service, move, halt]
    with tempfile.TemporaryDirectory() as folder:
        image = Path(folder) / "sequence probe.tvm"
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
        if host != ["HALT result=1 steps=12"] or host != modeled or host != measured[:-1]:
            raise AssertionError((host, modeled, measured))
        fields = dict(pair.split("=") for pair in measured[-1].split()[1:])
        # Two reservations read quota/use then update use. Activation
        # checks code size. Release decrements use. Four seven-word reads
        # authenticate publish, acquire, release and the final page walk.
        expected = {
            "controlReads": 2 * 3 + 1 + 1 + 4 * 7,
            "controlWrites": 7 + 3 + 2 * 7,
            "controlPeak": 7 + 7,
            "controlReserved": 7 + 5 * (2**31 - 1) + 7 * 3**12 + 5,
            "sequenceReads": 2,
            "sequenceWrites": 3,
            "sequencePeak": 1,
            "sequenceReserved": 729,
        }
        for name, value in expected.items():
            if int(fields[name]) != value:
                raise AssertionError((name, fields[name], value))
        print(*measured, sep="\n")


if __name__ == "__main__":
    check()
