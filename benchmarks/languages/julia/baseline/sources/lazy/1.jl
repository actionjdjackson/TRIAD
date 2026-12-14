state = -1
limit = 4
result = state < 0 ? limit - 1 : state == 0 ? 0 : limit + 1
if !(-4 <= result <= 4)
    println(stderr, "Overflow")
    exit(1)
end
println(result)
