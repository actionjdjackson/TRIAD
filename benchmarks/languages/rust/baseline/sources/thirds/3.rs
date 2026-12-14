fn main() {
    let part = 1;
    let denominator = 3;
    let numerator = part + part + part;
    if numerator % denominator == 0 {
        println!("{}", numerator / denominator);
    } else {
        let value = f64::from(numerator) / f64::from(denominator);
        println!("{value:.10}");
    }
}
