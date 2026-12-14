fn main() {
    let forward: i64 = 103;
    let reverse: i64 = 100;
    let tolerance: i64 = 2;
    assert!(tolerance >= 0);
    let delta = forward - reverse;
    let direction = if delta.abs() <= tolerance { 0 } else { delta.signum() };
    println!("{direction}");
}
