#include <iostream>
#include <algorithm>

int consensus(int a, int b) {
    return a == b ? a : 0;
}

int main() {
    std::cout << consensus(-1, +1);
}
