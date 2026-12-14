#include <iostream>
#include <utility>
#include <vector>

int main() {
    std::vector<int> a = {4, -2, 4, 0, 9, 1, -2};
    std::vector<std::pair<int, int>> pending;
    pending.emplace_back(0, static_cast<int>(a.size()) - 1);
    while (!pending.empty()) {
        auto [lo, hi] = pending.back();
        pending.pop_back();
        const int pivot = a[(lo + hi) / 2];
        int left = lo, i = lo, right = hi;
        while (i <= right) {
            if (a[i] < pivot) {
                std::swap(a[i++], a[left++]);
            } else if (a[i] > pivot) {
                std::swap(a[i], a[right--]);
            } else {
                ++i;
            }
        }
        if (lo < left - 1) {
            pending.emplace_back(lo, left - 1);
        }
        if (right + 1 < hi) {
            pending.emplace_back(right + 1, hi);
        }
    }
    std::cout << "[";
    for (int j = 0; j < static_cast<int>(a.size()); ++j) {
        std::cout << (j ? ", " : "") << a[j];
    }
    std::cout << "]\n" << a.back();
}
