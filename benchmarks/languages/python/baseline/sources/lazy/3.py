state = +1
maximum = 4
result = maximum - 1 if state < 0 else 0 if state == 0 else maximum + 1
if not -4 <= result <= 4:
    raise OverflowError("outside the two-trit range")
print(result)
