"""Reproduce M1A P5 on .NET 10 without changing either executable."""
import argparse
import csv
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import statistics
import subprocess
import time
import xml.etree.ElementTree as ET
import zipfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
EXAMPLES = ROOT / "examples/ternary-vm"
M1 = "TernaryVm.M1"
OLD = "TernaryVm"
ALLOWED = {M1, M1 + ".Core", "TRIAD.Architecture", "TRIAD.Float"}
ENV = {k: v for k, v in os.environ.items() if not k.lower().startswith(
    ("dotnet_jit", "complus_", "coreclr_", "dotnet_startup_hooks", "dotnet_additional_deps",
     "dotnet_tiered", "dotnet_enableprofiling", "dotnet_readytorun"))}
ENV.update(DOTNET_TieredCompilation="0", DOTNET_CLI_TELEMETRY_OPTOUT="1", CORECLR_ENABLE_PROFILING="0")


def need(ok, detail):
    if not ok:
        raise RuntimeError(detail)


def command(*args, code=0, env=ENV):
    r = subprocess.run(["dotnet", *map(str, args)], cwd=ROOT, env=env, capture_output=True, timeout=600)
    log = r.stderr.decode().strip()
    need(r.returncode == code, (args, r.returncode, log[-1200:], r.stdout[-1200:]))
    return r.stdout, log


def save(path, obj):
    path.write_text(json.dumps(obj, indent=2, sort_keys=True) + "\n", encoding="utf-8")


def table(path, rows):
    with path.open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")
        w.writeheader()
        w.writerows(rows)


def copy_project(src, dest):
    # Build only the project-reference closure, never copy bin/obj or Git data.
    src = src.resolve()
    target = dest / src.relative_to(ROOT)
    if target.exists():
        return
    shutil.copytree(src.parent, target.parent, ignore=shutil.ignore_patterns("bin", "obj", ".git"))
    for ref in ET.parse(src).iter("ProjectReference"):
        copy_project(src.parent / ref.attrib["Include"], dest)


def publish(project, target):
    command("publish", project, "-c", "Release", "-o", target, "-m:1", "-p:UseAppHost=false",
            "-p:DebugType=None", "-p:NuGetAudit=false", "--self-contained", "false")


def manifest(folder):
    return {p.relative_to(folder).as_posix(): [p.stat().st_size, hashlib.sha256(p.read_bytes()).hexdigest()]
            for p in folder.rglob("*") if p.is_file()}


def build(out):
    versions = {}
    for name in ("alone", "paired"):
        src = out / name / "source"
        src.mkdir(parents=True)
        shutil.copyfile(ROOT / "Directory.Build.props", src / "Directory.Build.props")
        for app in ([OLD, M1] if name == "paired" else [M1]):
            project = Path("tools") / app / (app + ".csproj")
            copy_project(ROOT / project, src)
            folder = out / name / app
            publish(src / project, folder)
            versions[name + "/" + app] = manifest(folder)
            if app == M1:
                deps = json.loads((folder / (app + ".deps.json")).read_text())
                need({k.split("/")[0] for k in deps["libraries"]} == ALLOWED, deps["libraries"])
                need({p.stem for p in folder.rglob("*.dll")} == ALLOWED, "unexpected assembly")
                need({p.stem for p in src.rglob("*.csproj")} == ALLOWED or name == "paired", name)
    save(out / "artifacts.json", versions)
    need(versions["alone/" + M1] == versions["paired/" + M1], "M1 publish differs, inspect artifacts.json")
    driver = out / "driver"
    driver.mkdir()
    for f in ("Probe.csproj", "Program.cs"):
        shutil.copyfile(HERE / f, driver / f)
    publish(driver / "Probe.csproj", out / "probe")
    return {k: sum(t[0] for t in files.values()) for k, files in versions.items()}


def a4(out, legacy):
    bench = runpy.run_path(str(ROOT / "scripts/benchmark-triad.py"))
    frozen = ROOT / "docs/ternary-vm-m1a"
    with (frozen / "summary.csv").open() as f:
        baseline = list(csv.DictReader(f))
    with (frozen / "trials.csv").open() as f:
        need(len(list(csv.DictReader(f))) == 840, "incomplete A4 trial archive")
    need(len(baseline) == 42, "incomplete A4 summary")
    # Compare only deterministic fields. Do not replace the frozen timing trials.
    ignored = set("tiered profiled medianMs p95Ms minMs maxMs medianAllocatedBytes stepsPerSecond driftPercent driftWarning".split())
    rows, differences = [], []
    images = out / "images"
    images.mkdir()
    pairs = {}
    for ref in baseline:
        name, mode, allocator = (ref[k] for k in ("workload", "mode", "allocator"))
        ext, result = bench["WORKLOADS"][name]
        image = images / f"{name}-{mode}.tvm"
        _, log = command(legacy, "compile", EXAMPLES / f"{name}.{ext}", "-o", image,
                         bench["MODES"][mode], "--tir-budget", 5000000)
        code, stack = map(int, re.search(r"Compiled (\d+) words; (\d+) stack words", log).groups())
        need(image.read_text().startswith("TRIADVM 2\n"), image)
        flags = ["--packed-allocator"] if allocator == "packed" else []
        stdout, err = command(legacy, "run", image, "--max-steps", 30000000, "--profile", *flags)
        profile = bench["profile_report"](err, stdout, result, allocator)
        bench["verify_metadata"](profile)
        pairs.setdefault((name, mode), {})[allocator] = profile
        record = dict(workload=name, mode=mode, allocator=allocator, codeWords=code, stackWords=stack,
                      imageSha256=bench["digest"](image.read_bytes()), profile=profile, tiered="disabled",
                      host={"summaries": {"true": {}}})
        row = bench["summary_rows"]([record])[0]
        rows.append(row)
        for k in ref.keys() - ignored:
            v = "" if row[k] is None else str(row[k])
            if v != ref[k]:
                differences.append([name, mode, allocator, k, ref[k], v])
    need(len(pairs) == 21, "missing allocator pair")
    for pair in pairs.values():
        bench["verify_pair"](pair["original"], pair["packed"])
    table(out / "a4.csv", rows)
    save(out / "a4-differences.json", differences)
    return len(differences)


def image(version, words, profile=False):
    header = f"TRIADVM {version}\n" + ("profile M1\n" if profile else "")
    return header + f"entry 0\nwords {len(words)}\n" + "\n".join(words) + "\n"


def fixtures(out, legacy, targets):
    codec = runpy.run_path(str(HERE.parent / "m1j-c3/check_guest.py"))
    li, trits = codec["li"], codec["trits"]
    halt = trits(1-13, 3) + "0"*24
    rows = []

    def case(name, vm, path, status, expected, *args):
        stdout, err = command(vm, "run", path, *args, code=status)
        need(not stdout and err and (expected is None or err.splitlines()[-1] == expected),
             (name, vm, stdout, err))
        if status == 2:
            need("HALT result=" not in err and "TRAP " not in err, err)
        rows.append(dict(case=name, target=vm.parent.parent.name + "/" + vm.stem,
                         options=" ".join(args), exit=status, diagnostic=err.splitlines()[-1]))

    def file(name, text):
        path = out / (name + ".tvm")
        path.write_text(text, encoding="ascii")
        return path

    allocators = [[], ["--packed-allocator"]]
    for v in range(1, 5):
        words = [li(0, 42), halt]
        valid = file(f"legacy{v}", image(v, words))
        trap = file(f"trap{v}", image(v, ["+++" + "0"*24]))
        bad = file(f"entry{v}", image(v, words).replace("entry 0", "entry 2"))
        for opts in allocators:
            case("v%d" % v, legacy, valid, 0, "HALT result=42 steps=2", *opts)
            case("trap%d" % v, legacy, trap, 1, "TRAP InvalidOpcode at pc=0", *opts)
            case("limit%d" % v, legacy, valid, 1, "INSTRUCTION LIMIT reached at pc=1",
                 *opts, "--max-steps", "1")
            case("entry%d" % v, legacy, bad, 2, None, *opts)
        for vm in targets:
            case("reject-v%d" % v, vm, valid, 2, "LOAD InvalidImage")

    for typ, token, value, version in [("ti<12>", "-37", "-37", 2), ("tf<21,6>", "1.5", "1.49999999986", 2),
                                       ("tf<18,9>", "1.5", "1.499999996", 4)]:
        source = out / "typed.tir"
        source.write_text(f"func @f(%x: {typ}) -> {typ} {{entry: ret %x}}\n")
        path = out / "typed.tvm"
        command(legacy, "compile", source, "-o", path, "--typed-entry")
        need(path.read_text().startswith(f"TRIADVM {version}\n"), typ)
        for opts in allocators:
            case(typ, legacy, path, 0, f"HALT result={value} steps=34", *opts, "--", token)
            if version == 2 and typ.startswith("ti"):
                case("bad-input", legacy, path, 1, "EXIT code=16 steps=29", *opts, "--", "abc")
    for name, text in [("unknown", image(7, [halt])), ("short", image(5, [halt], True)[:-28]),
                       ("foreign", image(5, [halt], True).replace("profile M1", "profile other"))]:
        path = file(name, text)
        for vm in [legacy, *targets]:
            case(name, vm, path, 2, None)
    for name, expected in [("m1-owned-object", "HALT result=42 steps=15"), ("m1-scalar-float", "HALT result=2 steps=6")]:
        path = EXAMPLES / (name + ".tvm")
        for opts in allocators:
            case(name, legacy, path, 2, None, *opts)
        for vm in targets:
            case(name, vm, path, 0, expected)
            case("packed", vm, path, 2, None, "--packed-allocator")
    for v in (5, 6):
        path = file(f"expanded{v}", image(v, [halt]))
        case(f"expanded{v}", legacy, path, 0, "HALT result=0 steps=1")
        case("packed-expanded", legacy, path, 2, None, "--packed-allocator")
        for vm in targets:
            case("expanded", vm, path, 2, "LOAD InvalidImage")
    table(out / "fixtures.csv", rows)
    # r0 counts down. Each taken branch targets the decrement instruction.
    loop = file("loop", image(5, [li(0, 20000), trits(5-13, 3) + trits(-4, 2)*2 + trits(-1, 20),
                                  trits(17-13, 3) + trits(-4, 2) + trits(-2, 22), halt], True))
    return len(rows), loop


def code_shape(text):
    # Ignore relocation addresses and per-process stack cookies. Keep method
    # signatures, instruction order, named managed targets and native code sizes.
    methods = {}
    for section in text.split("; Assembly listing for method ")[1:]:
        header, *lines = section.splitlines()
        if not header.startswith(("Triad.TernaryVm.M1.", "M1Cli:", "Program:")):
            continue
        ops = []
        for line in lines:
            if line.startswith("; Total bytes of code"):
                ops.append(line.strip())
            elif re.match(r"^\s+[a-zA-Z]", line):
                op = line.strip().split()[0]
                target = re.search(r"(?:Triad\.|M1Cli:|CORINFO_HELP_)[^\]\n;]+", line)
                ops.append(op + (" " + target[0] if target else ""))
        need(ops, header)
        methods.setdefault(header, []).append(ops)
    for method in ("M1Cli:MainEntry", "M1Processor:TryRun", "M1Processor:TryStep"):
        need(any(method + "(" in h for h in methods), f"No JIT trace for {method}")
    return methods


def trace(out, targets, guest, path, result):
    entries = []
    for vm in targets:
        name = vm.parent.parent.name
        base = out / (guest + "-" + name)
        modules, raw = base.with_suffix(".modules"), base.with_suffix(".jit")
        env = dict(ENV, DOTNET_STARTUP_HOOKS=str(out / "probe/Probe.dll"), TRIAD_MODULE_LOG=str(modules),
                   DOTNET_JitDisasm="*", DOTNET_JitDisasmAssemblies="TernaryVm.M1.Core TernaryVm.M1",
                   DOTNET_JitStdOutFile=str(raw))
        output, log = command(vm, "run", path, "--metadata", "modeled", "--profile-metadata", env=env)
        need(not output and log.startswith(result + "\nMETADATA mode=modeled "), log)
        names = modules.read_text().splitlines()
        loaded = {line.split(",")[0] for line in names}
        need({M1, M1+".Core", "Probe"} <= loaded, loaded)
        need(not (loaded - ALLOWED - {"Probe", "mscorlib", "netstandard"} -
                  {n for n in loaded if n.startswith(("System.", "Microsoft."))}), loaded)
        shape = code_shape(raw.read_text())
        save(base.with_suffix(".shape.json"), shape)
        entries.append(dict(modules=names, methods=shape, profile=log))
    need(entries[0] == entries[1], f"{guest} trace mismatch, inspect modules and code shapes")
    return dict(methods=len(entries[0]["methods"]), modules=entries[0]["modules"], profile=entries[0]["profile"])


def timing(out, targets, loop, rounds):
    rows = []
    driver = out / "probe/Probe.dll"
    expected = "HALT result=0 steps=40002"
    # Warm filesystem caches for both installations. Each timed startup
    # launches a fresh process, while the driver batches already-JITed calls.
    for vm in targets:
        command(vm, "--help")
        need(command(vm, "run", loop) == (b"", expected), vm)
    for i in range(rounds):
        for position, vm in enumerate(targets[::-1] if i % 2 else targets):
            start = time.perf_counter_ns()
            _, help_text = command(vm, "--help")
            startup = time.perf_counter_ns() - start
            need("Usage:" in help_text, help_text)
            for mode in ("host", "modeled"):
                args = ("run", loop, "--metadata", mode)
                start = time.perf_counter_ns()
                output, log = command(vm, *args)
                elapsed = time.perf_counter_ns() - start
                need(not output and log == expected, (output, log))
                data = json.loads(command(driver, vm, expected, *args)[0])
                rows.append(dict(round=i+1, position=position+1, build=vm.parent.parent.name, mode=mode,
                                 startupNs=startup, processNs=elapsed, **data,
                                 warmNs=data["ticks"]*1e9/data["frequency"]/data["count"],
                                 bytesPerRun=data["allocated"]/data["count"]))
    table(out / "samples.csv", rows)
    report = {}
    median = statistics.median
    for mode in ("host", "modeled"):
        groups = [[r for r in rows if r["build"] == name and r["mode"] == mode]
                  for name in ("alone", "paired")]
        need(len({r["bytesPerRun"] for group in groups for r in group}) == 1, f"{mode} allocation drift")
        report[mode] = {}
        for key in ("startupNs", "processNs", "warmNs", "bytesPerRun", "peakBytes"):
            a, b = ([r[key] for r in group] for group in groups)
            if not min(a + b):
                report[mode][key] = None
                continue
            def drift(values):
                half = len(values)//2
                return 100*(median(values[-half:])/median(values[:half])-1)
            report[mode][key] = dict(alone=median(a), paired=median(b),
                                     pairedChangePercent=median(100*(y/x-1) for x, y in zip(a, b)),
                                     aloneDriftPercent=drift(a), pairedDriftPercent=drift(b))
    return report


def finish(out, sizes, cases, loop, differences, rounds):
    targets = [out / n / M1 / (M1 + ".dll") for n in ("alone", "paired")]
    traces = {g: trace(out, targets, g, path, result) for g, path, result in [
        ("loop", loop, "HALT result=0 steps=40002"),
        ("owned", EXAMPLES / "m1-owned-object.tvm", "HALT result=42 steps=15")]}
    import platform
    report = dict(system=platform.system(), arch=platform.machine(), sdk=command("--version")[0].decode().strip(),
                  artifactBytes=sizes, fixtures=cases, a4Differences=differences, traces=traces,
                  settings=dict(tiered=False, profiler=False, rounds=rounds, warmups=3, batch=8),
                  timing=timing(out, targets, loop, rounds))
    save(out / "report.json", report)
    # Keep source copies, machine paths and raw JIT addresses local.
    with zipfile.ZipFile(out / "TRIAD-M1J-E-results.zip", "x", zipfile.ZIP_DEFLATED) as archive:
        for name in ("artifacts.json", "report.json", "samples.csv", "fixtures.csv",
                     "a4.csv", "a4-differences.json", "loop.tvm"):
            archive.write(out / name, name)
    print("Release bytes", sizes)
    print(f"{cases} cases, {differences} A4 differences, two matched execution traces")
    for mode, values in report["timing"].items():
        t = values["warmNs"]
        print(f"{mode} warm median ms alone={t['alone']/1e6:.3f} paired={t['paired']/1e6:.3f}")
    need(differences == 0, "Review a4-differences.json")
    print("Review paired samples and drift before accepting timing. No performance threshold applied.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--rounds", type=int, default=8)
    args = parser.parse_args()
    out = args.out.resolve()
    if args.rounds < 4 or args.rounds % 2:
        parser.error("Use an even number of rounds, at least four")
    if out.exists() or ROOT in out.parents:
        parser.error("Choose a fresh output directory outside the repository")
    out.mkdir(parents=True)
    (out / "dotnet-info.txt").write_bytes(command("--info")[0])
    print("Publishing independent Release trees", flush=True)
    sizes = build(out)
    legacy = out / "paired" / OLD / (OLD + ".dll")
    targets = [out / n / M1 / (M1 + ".dll") for n in ("alone", "paired")]
    print("Checking legacy, expanded and M1 images", flush=True)
    cases, loop = fixtures(out, legacy, targets)
    print("Replaying 42 A4 configurations", flush=True)
    differences = a4(out, legacy)
    print("Comparing JIT traces and alternating launches", flush=True)
    finish(out, sizes, cases, loop, differences, args.rounds)


if __name__ == "__main__":
    main()
