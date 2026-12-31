// R6C1 models an isolated scalar spill frame. Reject all other data addresses.
if (name == "sw.t" || name == "lw.t")
{
    const bool store = name == "sw.t";
    const auto &reg = operands.at(store ? 1 : 0);
    const auto sp = m_registers.load("sp");
    const Tint offset = std::stoll(operands.at(2));
    if (operands.size() != 3 || operands.at(store ? 0 : 1) != "sp" ||
        offset < 0 || offset % 4 || offset > 265720 || sp < initialSp - 1024 ||
        sp + offset + 4 > initialSp || (initialSp - sp) % 4) std::abort();
    if (store) spillWords[sp + offset] = m_registers.load(reg);
    else m_registers.store(reg, spillWords.at(sp + offset));
}
else if (name == "cmp.t")
{
    const Tint a = m_registers.load(operands.at(1)), b = m_registers.load(operands.at(2));
    m_registers.store(operands.at(0), (a > b) - (a < b));
}
else if (name == "sti.t")
{
    m_registers.store(operands.at(0), -m_registers.load(operands.at(1)));
}
else
