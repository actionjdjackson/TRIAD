#include <iostream>
#include <codecvt>
#include <locale>
#include <string>

int main() {
    const std::u32string word = U"A😀B";
    std::wstring_convert<std::codecvt_utf8<char32_t>, char32_t> utf8;
    std::cout << utf8.to_bytes(word)
              << " has " << word.size() << " scalars";
}
