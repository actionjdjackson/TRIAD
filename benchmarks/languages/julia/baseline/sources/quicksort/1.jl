let a = [4, -2, 4, 0, 9, 1, -2]
    stack = [(1, length(a))]
    while !isempty(stack)
        lo, hi = pop!(stack)
        pivot = a[(lo + hi) ÷ 2]
        left, i, right = lo, lo, hi
        while i <= right
            if a[i] < pivot
                a[i], a[left] = a[left], a[i]
                left += 1
                i += 1
            elseif a[i] > pivot
                a[i], a[right] = a[right], a[i]
                right -= 1
            else
                i += 1
            end
        end
        if lo < left - 1
            push!(stack, (lo, left - 1))
        end
        if right + 1 < hi
            push!(stack, (right + 1, hi))
        end
    end
    println(a)
    println(last(a))
end
