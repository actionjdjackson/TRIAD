from fractions import Fraction

part = Fraction(1, 3)
total = part + part + part
print(f"{float(total):.10g}")
