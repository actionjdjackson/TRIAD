let key = "cat"
    letters = "catrdog"
    left = [0, 0, 4, 0, 0, 0, 0]
    mid = [2, 3, 0, 0, 6, 7, 0]
    right = [5, 0, 0, 0, 0, 0, 0]
    value = [-1, 44, 55, 22, -1, -1, 33]
    node, i = 1, 1
    while node != 0 && i <= length(key)
        if key[i] < letters[node]
            node = left[node]
        elseif key[i] > letters[node]
            node = right[node]
        else
            i += 1
            if i <= length(key)
                node = mid[node]
            end
        end
    end
    println(node == 0 ? -1 : value[node])
end
