mod contracts;
use contracts::{construct, execute, InputError, ArithmeticOverflow};

// All emitted strings are fixed ASCII labels, decimal integers or fixed diagnostics.
fn quote(s: &str) -> String {
    assert!(s.bytes().all(|b| (32..127).contains(&b) && b != b'"' && b != b'\\'));
    format!("\"{}\"", s)
}
fn main() {
    let args: Vec<String> = std::env::args().collect();
    assert_eq!(args.len(), 5);
    let (a,b) = (args[3].parse().unwrap(), args[4].parse().unwrap());
    let mut trace = Vec::new();
    let (status,stage,value,diagnostic) = match construct(&args[1],a,b) {
        Err(e) => ("reject-input","construction",None,Some(match e {
            InputError::Trit => "trit out of range", InputError::Ti2 => "ti2 out of range"
        })),
        Ok(inputs) => match execute(&args[2],inputs,|s|trace.push(s)) {
            Ok(v) => ("ok","execution",v,None),
            Err(ArithmeticOverflow) => ("overflow","execution",None,Some("ti2 addition overflow")),
        },
    };
    println!("{{\"status\":{},\"stage\":{},\"value\":{},\"trace\":[{}],\"diagnostic\":{}}}",
        quote(status),quote(stage),value.map_or("null".into(),|v|v.to_string()),
        trace.iter().map(|s|quote(s)).collect::<Vec<_>>().join(","),
        diagnostic.map_or("null".into(),quote));
}
