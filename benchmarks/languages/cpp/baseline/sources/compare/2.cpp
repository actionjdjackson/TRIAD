#include <iostream>
#include <compare>

int main() {
    const auto order = 20 <=> 20;
    std::cout << ((order > 0) - (order < 0));
}
