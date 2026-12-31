"""Build an isolated experimental direct driver from the legacy R2R source."""
import argparse
import concurrent.futures
from pathlib import Path
import shutil
import subprocess

def change(path, old, new):
    src = path.read_text()
    if src.count(old) != 1:
        raise RuntimeError(f"Unexpected R2R revision at {path}: {old}")
    path.write_text(src.replace(old, new))

def build(root, out):
    if (root / "code/main.cpp").exists():
        root = root / "code"
    if not (root / "main.cpp").is_file() or root.resolve() in out.resolve().parents:
        raise ValueError("Use the R2R source directory and a separate new output directory")
    out.mkdir(parents=True, exist_ok=False)
    src = out / "code"
    src.mkdir()
    for folder in ["Assemblers", "Simulators", "Expressions", "Parsers", "Translators"]:
        for p in (root / folder).rglob("*"):
            if p.suffix in (".cpp", ".h", ".hpp") and not p.name.startswith("._"):
                dest = src / p.relative_to(root)
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(p, dest)
    shutil.copyfile(root / "logger.h", src / "logger.h")
    shutil.copyfile(Path(__file__).with_name("driver.cpp"), src / "main.cpp")
    for architecture in ("RV32I", "REBEL6"):
        file = src / "Assemblers" / architecture / "executableprogram.cpp"
        if "iter->second == nullptr;" in file.read_text():
            change(file, "iter->second == nullptr;", "")
    for op in ["add.t", "sub.t", "ecall.t"]:
        change(src / "Assemblers/REBEL6/assemblerutils.cpp", '// {"'+op+'"', '{"'+op+'"')
    cpu = src / "Simulators/REBEL6/Cpu/cpu.cpp"
    change(cpu, 'if (false)\n            {\n            }\n            // if     (name == "add.t")  InstructionExecutor::executeAdd_t(rdVal, rs1i, rs2i);', '''if (name == "add.t" || name == "sub.t")
            {
               constexpr Tint modulus = 282429536481LL; // 3^24
               rdVal = (name == "add.t" ? rs1i + rs2i : rs1i - rs2i) % modulus;
               if (rdVal > modulus/2) rdVal -= modulus;
               if (rdVal < -modulus/2) rdVal += modulus;
            }''')
    change(cpu, 'executeSystem(name);', '''if (name == "ecall.t")
               {
                  if (m_registers.load("a7") != 93) std::abort();
                  ++m_numberOfRanInstructions;
                  m_registers.printRegistry();
                  std::cout << "R6B exit=" << m_registers.load("a0") << std::endl;
                  return;
               }
               executeSystem(name);''')
    # R6C1 extension only in the disposable build tree.
    handler = Path(__file__).resolve().parents[1] / "r6c1/execute.inc"
    change(cpu, '#include "cpu.h"', '#include "cpu.h"\n#include <map>')
    init = "initRegisters(program.getProgramSizeTrytes());"
    change(cpu, init, init + """
         const Tint initialSp = m_registers.load("sp");
         std::map<Tint, Tint> spillWords;""")
    change(cpu, "switch (type)", handler.read_text() + "switch (type)")
    change(cpu, 'if (m_registers.load("a7") != 93)',
           'if (m_registers.load("sp") != initialSp || m_registers.load("a7") != 93)')
    flags = ["c++", "-std=c++20", "-O2", "-I", str(src)]
    for header in "cstdint algorithm limits cmath cstring array".split():
        flags.extend(["-include", header])
    def compile_one(p):
        obj = p.with_suffix(".o")
        subprocess.run(flags + ["-c", p, "-o", obj], check=True)
        return obj
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        objs = list(pool.map(compile_one, sorted(src.rglob("*.cpp"))))
    subprocess.run(["c++", *objs, "-o", out / "direct"], check=True)

if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("source", type=Path)
    ap.add_argument("output", type=Path)
    args = ap.parse_args()
    build(args.source.resolve(), args.output.resolve())
