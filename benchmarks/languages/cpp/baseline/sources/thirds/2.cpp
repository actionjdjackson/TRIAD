#include <iostream>
#include <iomanip>
#include <ratio>

int main() {
    using Third = std::ratio<1, 3>;
    using Sum = std::ratio_add<Third, Third>;
    std::cout << std::setprecision(10)
              << double(Sum::num) / Sum::den;
}
