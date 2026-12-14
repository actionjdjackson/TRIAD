fn main() {
    let direction = -1;
    let level = match direction {
        -1 => 7,
        0 => 8,
        1 => 9,
        _ => panic!("invalid direction"),
    };
    println!("{level}");
}
