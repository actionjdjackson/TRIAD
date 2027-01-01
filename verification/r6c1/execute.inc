// Isolated word model. The optional top 65536 trytes hold array headers and elements.
if (name == "sw.t" || name == "lw.t")
{
    const bool store = name == "sw.t";
    const auto &reg = operands.at(store ? 1 : 0);
    const auto sp = m_registers.load("sp");
    const Tint offset = std::stoll(operands.at(2));
    const auto &base = operands.at(store ? 0 : 1);
    const Tint frame = initialSp - sp;
    const Tint arena = frame >= 65536 ? 65536 : 0;
    const Tint boundary = initialSp - arena;
    const Tint address = m_registers.load(base) + offset;
    if (operands.size() != 3 || frame < arena || frame - arena > 1024 ||
        frame % 4 || offset < 0 || offset > 265720 || (address - sp) % 4) std::abort();
    if (base == "sp")
    {
        if (address < sp || address + 4 > boundary) std::abort();
    }
    else if (!arena || address < boundary || address + 4 > initialSp) std::abort();
    if (store) spillWords[address] = m_registers.load(reg);
    else m_registers.store(reg, spillWords.at(address));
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
