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
    # R6D uses the legacy tryte vector, with an independent optional map oracle.
    d = Path(__file__).resolve().parents[1] / "r6c2d"
    shutil.copyfile(d / "ram.h", src / "r6d_ram.h")
    header = src / "Assemblers/REBEL6/executableprogram.h"
    change(header, "void calculateMemorySize();", """void calculateMemorySize();
   std::uint32_t getInitializedDataTrytes() const { return m_heapSizeTrytes; }""")
    change(cpu, '#include "cpu.h"', '#include "cpu.h"\n#include "r6d_ram.h"')
    init = "initRegisters(program.getProgramSizeTrytes());"
    change(cpu, init, init + """
         const Tint initialSp = m_registers.load("sp");
         R6DRam memory(program, initialSp);""")
    change(cpu, "switch (type)", (d / "execute.inc").read_text() + "switch (type)")
    change(cpu, 'if (m_registers.load("a7") != 93)',
           'if (m_registers.load("sp") != initialSp || m_registers.load("a7") != 93)')
    change(cpu, 'std::cout << "R6B exit="', 'memory.report();\n                  std::cout << "R6B exit="')
    # Check sp writes immediately, even if no memory instructions follow.
    change(cpu, "            ++m_numberOfRanInstructions;\n            m_PC",
           """            if (!operands.empty() && (operands[0] == "sp" || operands[0] == "x2"))
               memory.frame(m_registers.load("sp"));
            ++m_numberOfRanInstructions;
            m_PC""")
    # Guard the original vector against invalid indices, including assembler data.
    ram = src / "Assemblers/REBEL6/executableprogram.cpp"
    change(ram, "   Trits trits;\n   TernaryLogic::tintToTrits",
           """   if (heapAddress > m_memory.size() || numTrytes > m_memory.size() - heapAddress)
      std::abort();
   Trits trits;
   TernaryLogic::tintToTrits""")
    change(ram, "   for(std::uint8_t i = 0; i < numTrytes; ++i)\n   {\n      out.push_back",
           """   if (heapAddress > m_memory.size() || numTrytes > m_memory.size() - heapAddress)
      std::abort();
   for(std::uint8_t i = 0; i < numTrytes; ++i)
   {
      out.push_back""")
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
