// Input is the entire unexpanded source wrapped in a function-like macro.
// Count each punctuation character, each identifier/literal and both delimiters.
extern crate proc_macro;
use proc_macro::{Delimiter, TokenStream, TokenTree};

fn count(input: TokenStream) -> usize {
    input.into_iter().map(|item| match item {
        TokenTree::Group(g) => {
            let delimiters = if g.delimiter() == Delimiter::None { 0 } else { 2 };
            delimiters + count(g.stream())
        }
        _ => 1,
    }).sum()
}

#[proc_macro]
pub fn size(input: TokenStream) -> TokenStream {
    count(input).to_string().parse().unwrap()
}
