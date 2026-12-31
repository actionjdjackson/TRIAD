if (name == "sw.t" || name == "lw.t")
{
    if (operands.size() != 3) std::abort();
    const bool store = name == "sw.t";
    const auto &reg = operands.at(store ? 1 : 0);
    const auto &base = operands.at(store ? 0 : 1);
    const bool spill = base == "sp" || base == "x2";
    const Tint addr = memory.address(m_registers.load("sp"), spill,
                                     m_registers.load(base), std::stoll(operands.at(2)));
    if (store) memory.write(addr, m_registers.load(reg), spill);
    else m_registers.store(reg, memory.read(addr, spill));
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
