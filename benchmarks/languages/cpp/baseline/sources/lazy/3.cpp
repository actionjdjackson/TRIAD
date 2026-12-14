#include <iostream>

int main() {
    const int state = +1;
    const int max = 4;
    const int result = state < 0 ? max - 1
                      : state == 0 ? 0 : max + 1;
    if (result < -4 || result > 4) {
        std::cerr << "Overflow";
        return 1;
    }
    std::cout << result;
}
