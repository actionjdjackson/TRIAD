fn main() {
    fn consensus(a: i32, b: i32) -> i32 {
        if a == b { a } else { 0 }
    }
    println!("{}", consensus(-1, 1));
}
