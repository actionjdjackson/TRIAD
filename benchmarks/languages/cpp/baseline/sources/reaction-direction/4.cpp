#include <iostream>

int main() {
    const int forward = 102;
    const int reverse = 100;
    const int tolerance = 2;
    const int delta = forward - reverse;
    std::cout << ((delta > tolerance) - (delta < -tolerance));
}
