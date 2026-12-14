let key = Array("cat".utf8)
let letters = Array("_catrdog".utf8)
let left = [0, 0, 0, 4, 0, 0, 0, 0]
let mid = [0, 2, 3, 0, 0, 6, 7, 0]
let right = [0, 5, 0, 0, 0, 0, 0, 0]
let value = [-1, -1, 44, 55, 22, -1, -1, 33]
var (node, i) = (1, 0)
while node != 0 && i < key.count {
    if key[i] < letters[node] {
        node = left[node]
    } else if key[i] > letters[node] {
        node = right[node]
    } else {
        i += 1
        if i < key.count {
            node = mid[node]
        }
    }
}
print(value[node])
