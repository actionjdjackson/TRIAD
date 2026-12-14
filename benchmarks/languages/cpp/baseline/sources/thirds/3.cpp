#include <iostream>
#include <iomanip>
#include <ratio>

int main() {
    using Third = std::ratio<1, 3>;
    using Two = std::ratio_add<Third, Third>;
    using Sum = std::ratio_add<Two, Third>;
    std::cout << std::setprecision(10)
              << double(Sum::num) / Sum::den;
}
