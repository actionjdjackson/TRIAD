start = -4
result = start + 1
if !(-4 <= result <= 4)
    println(stderr, "Overflow")
    exit(1)
end
println(result)
