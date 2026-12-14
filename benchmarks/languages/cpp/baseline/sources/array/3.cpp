#include <iostream>
#include <array>

int main() {
    const std::array original = {2, 3, 5};
    auto copy = original;
    copy[1] = 9;
    std::cout << copy.size();
}
