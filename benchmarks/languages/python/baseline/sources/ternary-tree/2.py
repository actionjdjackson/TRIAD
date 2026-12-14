key = "cat"
letters = "_catrdog"
left = [0, 0, 0, 4, 0, 0, 0, 0]
mid = [0, 2, 3, 0, 0, 6, 7, 0]
right = [0, 5, 0, 0, 0, 0, 0, 0]
value = [-1, -1, 44, 55, 22, -1, -1, 33]
node, i = 1, 0
while node and i < len(key):
    if key[i] < letters[node]:
        node = left[node]
    elif key[i] > letters[node]:
        node = right[node]
    else:
        i += 1
        if i == len(key):
            print(value[node])
            break
        node = mid[node]
else:
    print(-1)
