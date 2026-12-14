a = [4, -2, 4, 0, 9, 1, -2]
pending = [(0, len(a) - 1)]
while pending:
    lo, hi = pending.pop()
    pivot = a[(lo + hi) // 2]
    left = i = lo
    right = hi
    while i <= right:
        if a[i] < pivot:
            a[left], a[i] = a[i], a[left]
            left += 1
            i += 1
        elif a[i] > pivot:
            a[right], a[i] = a[i], a[right]
            right -= 1
        else:
            i += 1
    if lo < left - 1:
        pending.append((lo, left - 1))
    if right + 1 < hi:
        pending.append((right + 1, hi))
print(a)
print(a[-1])
