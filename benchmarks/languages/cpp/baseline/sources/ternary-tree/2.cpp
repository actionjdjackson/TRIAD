#include <iostream>
#include <string_view>

int main() {
    const std::string_view key = "cat";
    const std::string_view letters = "_catrdog";
    const int left[]  = {0,0,0,4,0,0,0,0};
    const int mid[]   = {0,2,3,0,0,6,7,0};
    const int right[] = {0,5,0,0,0,0,0,0};
    const int value[] = {-1,-1,44,55,22,-1,-1,33};
    int node = 1;
    std::size_t i = 0;
    while (node != 0 && i < key.size()) {
        if (key[i] < letters[node]) {
            node = left[node];
        } else if (key[i] > letters[node]) {
            node = right[node];
        } else if (++i == key.size()) {
            std::cout << value[node];
            return 0;
        } else {
            node = mid[node];
        }
    }
    std::cout << -1;
}
