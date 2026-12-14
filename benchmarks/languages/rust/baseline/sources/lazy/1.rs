fn main() {
    let state = -1;
    let max = 4;
    let result = match state {
        -1 => max - 1,
        0 => 0,
        1 => max + 1,
        _ => panic!("invalid state"),
    };
    if !(-4..=4).contains(&result) {
        eprintln!("Overflow");
        std::process::exit(1);
    }
    println!("{result}");
}
