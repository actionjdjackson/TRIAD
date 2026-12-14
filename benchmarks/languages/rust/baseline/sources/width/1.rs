fn main() {
    let start = -4;
    let result = start + 1;
    if !(-4..=4).contains(&result) {
        eprintln!("Overflow");
        std::process::exit(1);
    }
    println!("{result}");
}
