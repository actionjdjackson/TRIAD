enum InputError: Error { case trit, ti2 }
enum ArithmeticOverflow: Error { case addition }
struct Trit {
    let value: Int
    init(_ n: Int) throws {
        guard (-1...1).contains(n) else { throw InputError.trit }
        value = n
    }
}
struct Ti2 {
    let value: Int
    init(_ n: Int) throws {
        guard (-4...4).contains(n) else { throw InputError.ti2 }
        value = n
    }
    static func + (a: Ti2, b: Ti2) throws -> Ti2 {
        let n = a.value + b.value
        guard (-4...4).contains(n) else { throw ArithmeticOverflow.addition }
        return try Ti2(n)
    }
}
func choose(_ s: Trit, _ start: Ti2, _ mark: (String)->Void) throws -> Ti2 {
    func selected() throws -> Ti2 { switch s.value {
    case -1: mark("negative"); return try start + Ti2(-1)
    case 0: mark("zero"); return try Ti2(0)
    default: mark("positive"); return try start + Ti2(1)
    } }
    _ = try selected(); return try selected()
}
func standard(_ a: Trit,_ b: Trit) -> Trit { a.value <= b.value ? a : b }
func consensus(_ a: Trit,_ b: Trit) throws -> Trit { a.value == b.value ? a : try Trit(0) }
func scoped(_ a: Trit,_ b: Trit,_ emit: (String)->Void) throws {
    let policy: (Trit,Trit)throws->Trit = standard
    func observe(_ p: (Trit,Trit)throws->Trit) throws { emit(String(try p(a,b).value)) }
    try observe(policy)
    do {
        let policy = consensus
        try observe(policy)
        do { let policy = standard; try observe(policy) }
        try observe(policy)
    }
    try observe(policy)
}
enum Inputs { case add(Ti2,Ti2), select(Trit,Ti2), algebra(Trit,Trit) }
func construct(_ c: String,_ a: Int,_ b: Int) throws -> Inputs {
    switch c {
    case "B01": return try .add(Ti2(a),Ti2(b))
    case "B02": return try .select(Trit(a),Ti2(b))
    case "B03": return try .algebra(Trit(a),Trit(b))
    default: fatalError("unknown contract")
    }
}
func execute(_ m: String,_ inputs: Inputs,_ emit: (String)->Void) throws -> Int? {
    switch (inputs,m) {
    case let (.add(a,b),"add"): return try (a+b).value
    case let (.select(a,b),"select"): return try choose(a,b,{_ in}).value
    case let (.select(a,b),"trace"): return try choose(a,b,emit).value
    case let (.algebra(a,b),"std"): return standard(a,b).value
    case let (.algebra(a,b),"Consensus"): return try consensus(a,b).value
    case let (.algebra(a,b),"scope"): try scoped(a,b,emit); return nil
    default: fatalError("unknown mode")
    }
}
