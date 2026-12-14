start = -4
result = start + 1
if not -4 <= result <= 4:
    raise OverflowError("outside the two-trit range")
print(result)
