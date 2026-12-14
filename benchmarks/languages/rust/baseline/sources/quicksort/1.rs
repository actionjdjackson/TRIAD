use std::cmp::Ordering::{Equal, Greater, Less};

fn main() {
    let mut a = [4, -2, 4, 0, 9, 1, -2];
    let mut stack = vec![(0, a.len())];
    while let Some((lo, hi)) = stack.pop() {
        let pivot = a[lo + (hi - lo - 1) / 2];
        let (mut left, mut i, mut right) = (lo, lo, hi);
        while i < right {
            match a[i].cmp(&pivot) {
                Less => {
                    a.swap(i, left);
                    left += 1;
                    i += 1;
                }
                Greater => {
                    right -= 1;
                    a.swap(i, right);
                }
                Equal => i += 1,
            }
        }
        if left - lo > 1 {
            stack.push((lo, left));
        }
        if hi - right > 1 {
            stack.push((right, hi));
        }
    }
    println!("{a:?}");
    println!("{}", a.last().unwrap());
}
