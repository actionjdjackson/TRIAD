#include <iostream>

int main() {
    const int direction = -1;
    const int level = direction < 0 ? 7 : direction > 0 ? 9 : 8;
    std::cout << level;
}
