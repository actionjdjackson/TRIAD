struct InputError <: Exception
    domain::Symbol
end
struct ArithmeticOverflow <: Exception end
struct Trit
    value::Int
    function Trit(n::Int)
        -1 <= n <= 1 || throw(InputError(:trit))
        new(n)
    end
end
struct Ti2
    value::Int
    function Ti2(n::Int)
        -4 <= n <= 4 || throw(InputError(:ti2))
        new(n)
    end
end
function Base.:+(a::Ti2, b::Ti2)
    n = a.value + b.value
    -4 <= n <= 4 || throw(ArithmeticOverflow())
    Ti2(n)
end
function choose(s::Trit, start::Ti2, mark)
    mark("negative"); n = start + Ti2(-1)
    mark("zero"); z = Ti2(0)
    mark("positive"); p = start + Ti2(1)
    s.value < 0 ? n : s.value == 0 ? z : p
end
standard(a::Trit, b::Trit) = a.value <= b.value ? a : b
consensus(a::Trit, b::Trit) = a.value == b.value ? a : Trit(0)
function scoped(a::Trit,b::Trit,emit)
    observe(policy) = emit(string(policy(a,b).value))
    policy = standard
    observe(policy)
    let policy = consensus
        observe(policy)
        let policy = standard
            observe(policy)
        end
        observe(policy)
    end
    observe(policy)
    nothing
end
function construct(c,a,b)
    c == "B01" && return (Ti2(a),Ti2(b))
    c == "B02" && return (Trit(a),Ti2(b))
    c == "B03" && return (Trit(a),Trit(b))
    error("unknown contract")
end
function execute(c,m,a,b,emit)
    c == "B01" && m == "add" && return (a+b).value
    if c == "B02"
        m == "select" && return choose(a,b,_ -> nothing).value
        m == "trace" && return choose(a,b,emit).value
    elseif c == "B03"
        m == "std" && return standard(a,b).value
        m == "Consensus" && return consensus(a,b).value
        m == "scope" && return scoped(a,b,emit)
    end
    error("unknown mode")
end
