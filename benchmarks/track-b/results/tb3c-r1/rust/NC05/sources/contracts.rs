#[derive(Debug)]
pub enum InputError { Trit, Ti2 }
#[derive(Debug)]
pub struct ArithmeticOverflow;

#[derive(Clone, Copy)]
pub struct Trit(i32);
impl Trit {
    pub fn new(n: i32) -> Result<Self, InputError> {
        if (-1..=1).contains(&n) { Ok(Self(n)) } else { Err(InputError::Trit) }
    }
    pub fn value(self) -> i32 { self.0 }
}
#[derive(Clone, Copy)]
pub struct Ti2(i32);
impl Ti2 {
    pub fn new(n: i32) -> Result<Self, InputError> {
        if (-4..=4).contains(&n) { Ok(Self(n)) } else { Err(InputError::Ti2) }
    }
    pub fn value(self) -> i32 { self.0 }
    pub fn checked_add(self, other: Self) -> Result<Self, ArithmeticOverflow> {
        let n = self.0 + other.0;
        if (-4..=4).contains(&n) { Ok(Self(n)) } else { Err(ArithmeticOverflow) }
    }
}
pub fn choose(s: Trit, start: Ti2, mut mark: impl FnMut(String)) -> Result<Ti2, ArithmeticOverflow> {
    let mut selected=|| { match s.0 {
        -1 => { mark("negative".into()); start.checked_add(Ti2(-1)) }
        0 => { mark("zero".into()); Ok(Ti2(0)) }
        1 => { mark("positive".into()); start.checked_add(Ti2(1)) }
        _ => unreachable!(),
    } };
    selected()?; selected()
}
pub fn standard(a: Trit, b: Trit) -> Trit { Trit(a.0.min(b.0)) }
pub fn consensus(a: Trit, b: Trit) -> Trit { if a.0 == b.0 { a } else { Trit(0) } }
pub fn scoped(a: Trit, b: Trit, mut emit: impl FnMut(String)) {
    let policy = standard;
    let mut observe = |p: fn(Trit,Trit)->Trit| emit(p(a,b).0.to_string());
    observe(policy);
    {
        let policy = consensus;
        observe(policy);
        { let policy = standard; observe(policy); }
        observe(policy);
    }
    observe(policy);
}
pub enum Inputs { Add(Ti2, Ti2), Select(Trit, Ti2), Algebra(Trit, Trit) }
pub fn construct(contract: &str, a: i32, b: i32) -> Result<Inputs, InputError> {
    match contract {
        "B01" => Ok(Inputs::Add(Ti2::new(a)?, Ti2::new(b)?)),
        "B02" => Ok(Inputs::Select(Trit::new(a)?, Ti2::new(b)?)),
        "B03" => Ok(Inputs::Algebra(Trit::new(a)?, Trit::new(b)?)),
        _ => panic!("unknown contract"),
    }
}
pub fn execute(mode: &str, inputs: Inputs, emit: impl FnMut(String)) -> Result<Option<i32>, ArithmeticOverflow> {
    match (inputs, mode) {
        (Inputs::Add(a,b), "add") => Ok(Some(a.checked_add(b)?.value())),
        (Inputs::Select(a,b), "select") => Ok(Some(choose(a,b, |_| {})?.value())),
        (Inputs::Select(a,b), "trace") => Ok(Some(choose(a,b,emit)?.value())),
        (Inputs::Algebra(a,b), "std") => Ok(Some(standard(a,b).value())),
        (Inputs::Algebra(a,b), "Consensus") => Ok(Some(consensus(a,b).value())),
        (Inputs::Algebra(a,b), "scope") => { scoped(a,b,emit); Ok(None) }
        _ => panic!("unknown mode"),
    }
}
