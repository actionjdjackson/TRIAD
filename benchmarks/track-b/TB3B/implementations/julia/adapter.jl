include("contracts.jl")
# Wire strings are fixed ASCII labels, decimal integers or fixed diagnostics.
function quotejson(s)
    @assert all(c -> ' ' <= c <= '~' && c != '"' && c != '\\', s)
    "\"" * s * "\""
end
function main(args)
    c,m,rawa,rawb = args
    a,b = parse(Int,rawa),parse(Int,rawb)
    status,stage,value,diagnostic = "ok","execution",nothing,nothing
    trace = String[]
    inputs = try
        construct(c,a,b)
    catch e
        e isa InputError || rethrow()
        status,stage,diagnostic = "reject-input","construction",string(e.domain)*" out of range"
        nothing
    end
    if inputs !== nothing
        try
            value = execute(c,m,inputs...,s -> push!(trace,s))
        catch e
            e isa ArithmeticOverflow || rethrow()
            status,diagnostic = "overflow","ti2 addition overflow"
        end
    end
    println("{\"status\":",quotejson(status),",\"stage\":",quotejson(stage),
        ",\"value\":",value === nothing ? "null" : string(value),
        ",\"trace\":[",join(quotejson.(trace),","),"],\"diagnostic\":",
        diagnostic === nothing ? "null" : quotejson(diagnostic),"}")
end
main(ARGS)
