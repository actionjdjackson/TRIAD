use std::cmp::Ordering::{Equal, Greater, Less};

fn main() {
    let key = "car".as_bytes();
    let letters = b"_catrdog";
    let left = [0, 0, 0, 4, 0, 0, 0, 0];
    let mid = [0, 2, 3, 0, 0, 6, 7, 0];
    let right = [0, 5, 0, 0, 0, 0, 0, 0];
    let value = [-1, -1, 44, 55, 22, -1, -1, 33];
    let (mut node, mut i) = (1usize, 0usize);
    while node != 0 && i < key.len() {
        match key[i].cmp(&letters[node]) {
            Less => node = left[node],
            Greater => node = right[node],
            Equal => {
                i += 1;
                if i == key.len() {
                    println!("{}", value[node]);
                    return;
                }
                node = mid[node];
            }
        }
    }
    println!("-1");
}
