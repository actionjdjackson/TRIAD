forward = 100
reverse = 100
tolerance = 2
@assert tolerance >= 0
delta = forward - reverse
println(abs(delta) <= tolerance ? 0 : sign(delta))
