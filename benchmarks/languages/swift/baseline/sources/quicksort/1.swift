var a = [4, -2, 4, 0, 9, 1, -2]
var stack = [(0, a.count)]
while let (lo, hi) = stack.popLast() {
    let pivot = a[lo + (hi - lo - 1) / 2]
    var (left, i, right) = (lo, lo, hi)
    while i < right {
        if a[i] < pivot {
            a.swapAt(i, left)
            left += 1
            i += 1
        } else if a[i] > pivot {
            right -= 1
            a.swapAt(i, right)
        } else {
            i += 1
        }
    }
    if left - lo > 1 {
        stack.append((lo, left))
    }
    if hi - right > 1 {
        stack.append((right, hi))
    }
}
print(a)
print(a.last!)
