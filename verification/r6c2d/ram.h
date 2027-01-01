#pragma once
#include <cstdlib>
#include <iostream>
#include <map>
#include <set>
#include <string>
#include "Assemblers/REBEL6/executableprogram.h"

// Experimental direct driver only. Addresses are in six-trit trytes.
class R6DRam {
    using Program = Assemblers::REBEL6::ExecutableProgram;
    Program &program;
    const Tint top, floor;
    const std::string mode;
    std::map<Tint, Tint> oracle;
    std::set<Tint> initialized;
    Tint peak = 0;
    unsigned long long reads = 0, writes = 0, spillReads = 0, spillWrites = 0;
    unsigned long long arenaReads = 0, arenaWrites = 0;

    [[noreturn]] static void reject(const char *reason) {
        std::cerr << "R6D reject: " << reason << std::endl;
        std::exit(86);
    }

    static constexpr Tint maxWord = 141214768240LL; // (3^24-1)/2
    static constexpr Tint base = 729;

    // Independent balanced base-729 decomposition, used to check legacy
    // tintToTrits/storeToHeap output. One digit is a signed six-trit tryte.
    static Trytes split(Tint word) {
        Trytes result;
        for (int i = 0; i < 4; ++i) {
            Tint digit = word % base;
            if (digit > 364) digit -= base;
            if (digit < -364) digit += base;
            result.push_back(static_cast<Tryte>(digit));
            word = (word - digit) / base;
        }
        if (word) reject("word width");
        return result;
    }

    static Tint join(const Trytes &parts) {
        if (parts.size() != 4) reject("tryte count");
        Tint result = 0;
        for (auto i = parts.rbegin(); i != parts.rend(); ++i) {
            if (*i < -364 || *i > 364) reject("tryte range");
            result = result * base + *i;
        }
        return result;
    }

public:
    R6DRam(Program &p, Tint initialSp)
        : program(p), top(initialSp),
          floor(p.getInstructionsSizeTrytes() + Tint(p.getInitializedDataTrytes())),
          mode(std::getenv("R6D_MEMORY") ? std::getenv("R6D_MEMORY") : "compare") {
        if (mode != "compare" && mode != "map" && mode != "ram") reject("mode");
        if (top != p.getProgramSizeTrytes() || top % 4 || floor > top)
            reject("memory geometry");
    }

    void frame(Tint sp) {
        if (sp < floor || sp > top) reject("stack/data collision");
        const Tint trytes = top - sp;
        const Tint arena = trytes >= 65536 ? 65536 : 0;
        if (trytes % 4 || trytes - arena > 1024) reject("stack frame");
        if (trytes > peak) peak = trytes;
    }

    Tint address(Tint sp, bool spill, Tint pointer, Tint offset) {
        frame(sp);
        const Tint size = top - sp;
        const Tint arena = size >= 65536 ? 65536 : 0;
        const Tint boundary = top - arena;
        if (offset < 0 || offset > 265720 || pointer < floor || pointer > top)
            reject("address range");
        const Tint addr = pointer + offset;
        if (addr < floor || addr > top - 4) reject("address range");
        if (addr % 4) reject("alignment");
        if (spill) {
            if (pointer != sp || addr < sp || addr + 4 > boundary) reject("spill region");
        } else if (!arena || addr < boundary || addr + 4 > top) reject("array region");
        return addr;
    }

    void write(Tint addr, Tint value, bool spill) {
        if (value < -maxWord || value > maxWord) reject("word width");
        if (mode != "ram") oracle[addr] = value;
        if (mode != "map") {
            // The actual upstream vector and its balanced-ternary writer.
            program.storeToHeap(static_cast<std::int32_t>(addr), value, 4);
            if (mode == "compare") {
                Trytes raw;
                program.loadFromHeap(static_cast<std::int32_t>(addr), 4, raw);
                if (raw != split(value) || join(raw) != value) reject("RAM encoding disagreement");
            }
        }
        initialized.insert(addr);
        ++writes;
        if (spill) ++spillWrites; else ++arenaWrites;
    }

    Tint read(Tint addr, bool spill) {
        if (!initialized.count(addr)) reject("uninitialized read");
        Tint result;
        if (mode == "map") result = oracle.at(addr);
        else {
            Trytes raw;
            program.loadFromHeap(static_cast<std::int32_t>(addr), 4, raw);
            result = join(raw);
            if (mode == "compare" && result != oracle.at(addr)) reject("RAM read disagreement");
        }
        ++reads;
        if (spill) ++spillReads; else ++arenaReads;
        return result;
    }

    void report() const {
        std::cout << "R6D memory=" << mode << " reads=" << reads << " writes=" << writes
                  << " spillReads=" << spillReads << " spillWrites=" << spillWrites
                  << " arenaReads=" << arenaReads << " arenaWrites=" << arenaWrites
                  << " initializedWords=" << initialized.size()
                  << " peakFrameTrytes=" << peak << std::endl;
    }
};
