"""Capacity-policy cost model; metrics are modeled ternary words, not time."""

from __future__ import annotations

from dataclasses import dataclass
from typing import Iterable


BACKING_HEADER_WORDS = 4
IDENTITY_WORDS = 2


@dataclass(frozen=True)
class GrowthResult:
    strategy: str
    element_width_words: int
    logical_budget_words: int
    successful_appends: int
    rejected_appends: int
    growth_operations: int
    fallback_candidates: int
    final_length: int
    final_capacity: int
    final_unused_capacity_words: int
    payload_words_copied: int
    words_allocated: int
    words_reclaimed: int
    peak_live_words: int


def _candidates(strategy: str, capacity: int, required: int,
                maximum: int) -> list[int]:
    if strategy == "exact-fit-research":
        return [required] if required <= maximum else []
    if strategy == "double":
        candidate = min(maximum, max(required, capacity * 2))
        return [candidate] if candidate > capacity else []
    if strategy != "adaptive-3x-2x-1.5x":
        raise ValueError(f"Unknown strategy: {strategy}")
    if capacity == 0:
        return [required] if required <= maximum else []
    result: list[int] = []
    for numerator, denominator in ((3, 1), (2, 1), (3, 2)):
        grown = (capacity * numerator + denominator - 1) // denominator
        candidate = min(maximum, max(required, grown))
        if candidate > capacity and candidate not in result:
            result.append(candidate)
    return result


def simulate_growth(
    strategy: str,
    element_width_words: int,
    append_batches: Iterable[int],
    *,
    initial_length: int = 4,
    initial_capacity: int = 4,
    logical_budget_words: int = 1 << 20,
) -> GrowthResult:
    """Compare candidate schedules with full old+new staging charged."""
    if element_width_words < 1 or initial_length < 0:
        raise ValueError("Invalid element geometry.")
    if initial_capacity < initial_length or logical_budget_words <= 0:
        raise ValueError("Invalid initial capacity or logical budget.")
    capacity = initial_capacity
    length = initial_length
    maximum = max(
        0,
        (logical_budget_words - IDENTITY_WORDS - BACKING_HEADER_WORDS) //
        element_width_words,
    )
    if capacity > maximum:
        raise ValueError("Initial capacity exceeds the logical budget.")
    live_words = IDENTITY_WORDS + BACKING_HEADER_WORDS + capacity * element_width_words
    allocated = live_words
    reclaimed = 0
    peak = live_words
    copied = 0
    growths = 0
    fallbacks = 0
    successes = 0
    rejected = 0

    for batch in append_batches:
        if type(batch) is not int or batch < 0:
            raise ValueError("Append batch sizes must be nonnegative integers.")
        if batch == 0:
            successes += 1
            continue
        required = length + batch
        candidates = ([capacity] if required <= capacity else
                      _candidates(strategy, capacity, required, maximum))
        if not candidates:
            rejected += 1
            break
        chosen = None
        for candidate in candidates:
            if candidate <= capacity:
                chosen = candidate
                break
            old_backing_words = BACKING_HEADER_WORDS + capacity * element_width_words
            new_backing_words = BACKING_HEADER_WORDS + candidate * element_width_words
            staged_peak = IDENTITY_WORDS + old_backing_words + new_backing_words
            if staged_peak <= logical_budget_words:
                chosen = candidate
                peak = max(peak, staged_peak)
                allocated += new_backing_words
                reclaimed += old_backing_words
                copied += length * element_width_words
                growths += 1
                live_words = IDENTITY_WORDS + new_backing_words
                capacity = candidate
                break
            fallbacks += 1
        if chosen is None:
            rejected += 1
            break
        length = required
        successes += 1

    final_backing_words = BACKING_HEADER_WORDS + capacity * element_width_words
    reclaimed += final_backing_words + IDENTITY_WORDS
    return GrowthResult(
        strategy=strategy,
        element_width_words=element_width_words,
        logical_budget_words=logical_budget_words,
        successful_appends=successes,
        rejected_appends=rejected,
        growth_operations=growths,
        fallback_candidates=fallbacks,
        final_length=length,
        final_capacity=capacity,
        final_unused_capacity_words=(capacity - length) * element_width_words,
        payload_words_copied=copied,
        words_allocated=allocated,
        words_reclaimed=reclaimed,
        peak_live_words=peak,
    )


def compare_default_workloads() -> list[GrowthResult]:
    """Reproducible append patterns compared under a generous word budget."""
    one_at_a_time = [1] * 96
    short_tail = [1] * 9
    batched = [7, 1, 13, 2, 9, 3, 17, 1, 11, 4, 19, 2]
    results = []
    for width in (1, 2, 3):
        for strategy in (
            "exact-fit-research",
            "double",
            "adaptive-3x-2x-1.5x",
        ):
            for name, batches, budget in (
                ("single-appends", one_at_a_time, 1 << 20),
                ("short-tail", short_tail, 1 << 20),
                ("mixed-batches", batched, 1 << 20),
            ):
                result = simulate_growth(
                    strategy, width, batches,
                    initial_length=4, initial_capacity=4,
                    logical_budget_words=budget,
                )
                results.append(result)
    return results
