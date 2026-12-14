#include <iostream>
#include <iomanip>
#include <ratio>

int main() {
    using Third = std::ratio<1, 3>;
    using Sum = Third;
    std::cout << std::setprecision(10)
              << double(Sum::num) / Sum::den;
}
