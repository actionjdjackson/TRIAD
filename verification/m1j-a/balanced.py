"""Independent digit-level reference for protected 27-trit fields."""


def digits(value, width):
    """Low trit first. The carry stays inside this unsigned residue field."""
    if width <= 0 or not 0 <= value < 3**width:
        raise ValueError("field out of range")
    result = []
    for _ in range(width):
        value, shifted = divmod(value + 1, 3)
        result.append(shifted - 1)
    return result


def word(*fields):
    trits = [d for value, width in fields for d in digits(value, width)]
    if len(trits) != 27:
        raise ValueError("expected 27 trits")
    result = 0
    for trit in reversed(trits):
        result = 3 * result + trit
    return result
