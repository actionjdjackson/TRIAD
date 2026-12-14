"""LB-2 Rust 2021 standalone source generator. Inputs come from LB-1, never its outputs."""
import json

PILOT = ('polarity/1', 'width/3', 'thirds/3', 'strings/4', 'quicksort/1')


def main(body, imports=''):
    header = imports + '\n\n' if imports else ''
    return header + 'fn main() {\n' + ''.join('    ' + line + '\n' for line in body.splitlines()) + '}\n'


def checked(expression):
    return expression + '''
if !(-4..=4).contains(&result) {
    eprintln!("Overflow");
    std::process::exit(1);
}
println!("{result}");'''


def program(case):
    name = case['id'].split('/')[0]
    args = case['inputs']
    x = args[0]
    if name == 'polarity':
        return main(f'let direction = {x};' + """
let level = match direction {
    -1 => 7,
    0 => 8,
    1 => 9,
    _ => panic!("invalid direction"),
};
println!("{level}");""")
    if name == 'width':
        return main(checked(f'let start = {x};\nlet result = start + {args[1]};'))
    if name == 'thirds':
        addition = ' + '.join(['part'] * x)
        return main('let part = 1;\nlet denominator = 3;\n' + f'let numerator = {addition};' + """
if numerator % denominator == 0 {
    println!("{}", numerator / denominator);
} else {
    let value = f64::from(numerator) / f64::from(denominator);
    println!("{value:.10}");
}""")
    if name == 'strings':
        action = {
            'Join': 'println!("{}", String::from("TRIAD ") + word);',
            'Interpolate': 'println!("{word} has {} scalars", word.chars().count());',
            'Count': 'println!("{}", word.chars().count());',
            'Index': 'println!("{}", word.chars().nth(1).unwrap());',
        }[args[1]]
        return main('let word = ' + json.dumps(x, ensure_ascii=False) + ';\n' + action)
    if name == 'quicksort':
        return main(f'let mut a = {x};' + """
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
println!("{}", a.last().unwrap());""", 'use std::cmp::Ordering::{Equal, Greater, Less};')
    return remaining(name, args)


def remaining(name, args):
    x = args[0]
    if name == 'compare':
        return main(f'let order = {x}.cmp(&{args[1]});' + '\nprintln!("{}", order as i8);')
    if name == 'invert':
        return main(f'let signal = {x};' + '\nprintln!("{}", -signal);')
    if name == 'condition':
        return main(f'let signal = {x};' + '\nprintln!("{}", i32::from(signal != 0));')
    if name == 'lazy':
        return main(checked(f'let state = {x};\nlet max = {args[1]};' + """
let result = match state {
    -1 => max - 1,
    0 => 0,
    1 => max + 1,
    _ => panic!("invalid state"),
};"""))
    if name == 'loop':
        return main(f'let mut total = 0;\nfor i in 1..={x}' + """ {
    total += i;
}
println!("{total}");""")
    if name == 'array':
        _, index, value, which = args
        read = {'Original': f'original[{index}]', 'Copy': f'copy[{index}]', 'Length': 'copy.len()'}[which]
        return main(f'let original = {x};\nlet mut copy = original;\ncopy[{index}] = {value};\nprintln!("{{}}", {read});')
    if name == 'algebra':
        op = {'Standard': 'std::cmp::min', 'Consensus': 'consensus'}[x]
        return main('fn consensus(a: i32, b: i32) -> i32 {\n    if a == b { a } else { 0 }\n}\n'
                    + f'println!("{{}}", {op}({args[1]}, {args[2]}));')
    if name == 'reaction-direction':
        return main(f'let forward: i64 = {x};\nlet reverse: i64 = {args[1]};\nlet tolerance: i64 = {args[2]};' + """
assert!(tolerance >= 0);
let delta = forward - reverse;
let direction = if delta.abs() <= tolerance { 0 } else { delta.signum() };
println!("{direction}");""")
    if name == 'ternary-tree':
        return main('let key = ' + json.dumps(x) + """.as_bytes();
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
println!("-1");""", 'use std::cmp::Ordering::{Equal, Greater, Less};')
    raise ValueError(name)
