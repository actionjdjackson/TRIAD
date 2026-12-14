#include <iostream>

int main() {
    const int start = -4;
    const int result = start + 1;
    if (result < -4 || result > 4) {
        std::cerr << "Overflow";
        return 1;
    }
    std::cout << result;
}
