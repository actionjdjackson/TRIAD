#include <iostream>
#include <string>

int main() {
    const std::u32string word = U"A😀B";
    std::cout << word.size();
}
