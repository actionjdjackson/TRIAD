"""Check guest dispatch and failure precedence without a privileged CLI."""
from pathlib import Path
import runpy
import subprocess
import tempfile


def check():
    here = Path(__file__).resolve().parent
    codec = runpy.run_path(str(here.parent / "m1j-c3/check_guest.py"))
    li, trits = codec["li"], codec["trits"]
    app = here.parents[1] / "tools/TernaryVm.M1/bin/Release/net10.0/TernaryVm.M1.dll"
    syscall = trits(24-13, 3) + trits(4, 2) + "+" + "0"*21
    halt = trits(1-13, 3) + "0"*24
    # Malformed rights must not allow a user to probe the supervisor path.
    cases = [(4392, 1, "AccessDenied"), (4392, 2, "AccessDenied"),
             (4393, 1, "InvalidHandle"), (4397, 1, "InvalidSystemCall")]
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "user placement.tvm"
        for selector, rights, trap in cases:
            words = [li(0, 1), li(2, 1), li(3, rights), li(5, selector), syscall, halt]
            path.write_text("TRIADVM 5\nprofile M1\nentry 0\nwords 6\n" +
                            "\n".join(words) + "\n", encoding="ascii")
            for mode, profile in [("host", False), ("modeled", False), ("modeled", True)]:
                args = ["dotnet", str(app), "run", str(path), "--metadata", mode]
                if profile:
                    args.append("--profile-metadata")
                r = subprocess.run(args, capture_output=True, text=True, timeout=30)
                lines = r.stderr.splitlines()
                if (r.returncode != 1 or r.stdout or len(lines) != 1 + profile or
                        lines[0] != f"TRAP {trap} at pc=4 steps=5"):
                    raise AssertionError((args, r))
                if profile:
                    fields = dict(item.split("=") for item in lines[1].split()[1:])
                    # Code admission is the only reservation. No placement
                    # record, new handle or second payload frame is allowed.
                    for key, value in dict(controlWrites=8, controlPeak=7, handleWrites=0,
                                           handlePeak=0, resident=1).items():
                        if int(fields[key]) != value:
                            raise AssertionError((selector, key, fields[key], value))
            print(f"SYS 13/{selector} rights={rights} {trap} in all three CLI modes")


if __name__ == "__main__":
    check()
