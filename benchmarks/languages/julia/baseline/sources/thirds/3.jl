using Printf

part = 1 // 3
value = part + part + part
if isinteger(value)
    println(numerator(value))
else
    @printf("%.10f\n", Float64(value))
end
