forward = 103
reverse = 100
tolerance = 2
delta = forward - reverse
print((delta > tolerance) - (delta < -tolerance))
