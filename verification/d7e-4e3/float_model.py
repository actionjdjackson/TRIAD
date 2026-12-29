"""Exact float encodings and independent array semantics/COW models."""

from __future__ import annotations

from dataclasses import dataclass
from fractions import Fraction
from typing import Any, Iterable


PROTECTED_WORD_TRITS = 27
IDENTITY_HEADER_WORDS = 2
BACKING_HEADER_WORDS = 4
EXISTING_FLOAT_TAGS = {
    (18, 9): 30,
    (21, 6): 31,
}


def balanced_digits(value: int, width: int) -> tuple[int, ...]:
    if type(value) is not int or type(width) is not int or width < 1:
        raise ValueError("A balanced-ternary field needs an integer and positive width.")
    limit = (3**width - 1) // 2
    if not -limit <= value <= limit:
        raise ValueError(f"{value} does not fit a signed {width}-trit field.")
    digits = []
    remaining = value
    for _ in range(width):
        remaining, digit = divmod(remaining, 3)
        if digit == 2:
            digit = -1
            remaining += 1
        digits.append(digit)
    if remaining:
        raise AssertionError("Balanced-ternary conversion left an unencoded carry.")
    return tuple(reversed(digits))


def digits_to_integer(digits: Iterable[int]) -> int:
    value = 0
    for digit in digits:
        if type(digit) is not int or digit not in (-1, 0, 1):
            raise ValueError("A trit must be exactly -1, 0 or +1.")
        value = value * 3 + digit
    return value


@dataclass(frozen=True, order=True)
class FloatFormat:
    precision: int
    exponent_width: int

    def __post_init__(self) -> None:
        if type(self.precision) is not int or not 2 <= self.precision <= 256:
            raise ValueError("TIR precision must be 2..256 trits.")
        if type(self.exponent_width) is not int or not 2 <= self.exponent_width <= 9:
            raise ValueError("TIR exponent width must be 2..9 trits.")

    @property
    def maximum_significand(self) -> int:
        return (3**self.precision - 1) // 2

    @property
    def minimum_normal_significand(self) -> int:
        return (3 ** (self.precision - 1) + 1) // 2

    @property
    def minimum_exponent(self) -> int:
        return -((3**self.exponent_width - 1) // 2)

    @property
    def maximum_exponent(self) -> int:
        return -self.minimum_exponent - 1

    @property
    def field_trit_count(self) -> int:
        return self.precision + self.exponent_width

    @property
    def minimum_packed_words(self) -> int:
        """Words required by a dense fixed-field encoding, not an assigned ABI."""
        return max(1, (self.field_trit_count + PROTECTED_WORD_TRITS - 1) // PROTECTED_WORD_TRITS)

    @property
    def protected_tag(self) -> int | None:
        return EXISTING_FLOAT_TAGS.get((self.precision, self.exponent_width))

    @property
    def name(self) -> str:
        return f"tf<{self.precision},{self.exponent_width}>"

    def as_json(self) -> dict[str, int | str]:
        return {
            "type": self.name,
            "precision_trits": self.precision,
            "exponent_trits": self.exponent_width,
        }


class InvalidFloatEncoding(ValueError):
    pass


@dataclass(frozen=True)
class FloatEncoding:
    """Canonical exact float fields; no host binary floating-point value exists."""

    format: FloatFormat
    kind: str
    significand: int
    exponent: int

    def __post_init__(self) -> None:
        fmt = self.format
        if self.kind == "finite":
            if type(self.significand) is not int or type(self.exponent) is not int:
                raise InvalidFloatEncoding("Finite fields must be integers.")
            if self.exponent < fmt.minimum_exponent or self.exponent > fmt.maximum_exponent:
                raise InvalidFloatEncoding("Finite exponent is outside the format.")
            if abs(self.significand) > fmt.maximum_significand:
                raise InvalidFloatEncoding("Significand is outside the format.")
            if self.significand == 0:
                if self.exponent != fmt.minimum_exponent:
                    raise InvalidFloatEncoding("Zero requires the minimum exponent.")
            elif (self.exponent != fmt.minimum_exponent
                  and abs(self.significand) < fmt.minimum_normal_significand):
                raise InvalidFloatEncoding("Subnormal significands require the minimum exponent.")
            return
        if self.exponent != fmt.maximum_exponent + 1:
            raise InvalidFloatEncoding("Special values require the reserved exponent.")
        if self.kind == "positive_infinity" and self.significand == fmt.maximum_significand:
            return
        if self.kind == "negative_infinity" and self.significand == -fmt.maximum_significand:
            return
        if self.kind == "nan" and self.significand == 0:
            return
        raise InvalidFloatEncoding("Invalid special-value encoding.")

    @classmethod
    def finite(cls, fmt: FloatFormat, significand: int, exponent: int) -> FloatEncoding:
        return cls(fmt, "finite", significand, exponent)

    @classmethod
    def zero(cls, fmt: FloatFormat) -> FloatEncoding:
        return cls.finite(fmt, 0, fmt.minimum_exponent)

    @classmethod
    def infinity(cls, fmt: FloatFormat, sign: int) -> FloatEncoding:
        if sign not in (-1, 1):
            raise ValueError("Infinity sign must be -1 or +1.")
        return cls(fmt, "positive_infinity" if sign > 0 else "negative_infinity",
                   sign * fmt.maximum_significand, fmt.maximum_exponent + 1)

    @classmethod
    def nan(cls, fmt: FloatFormat) -> FloatEncoding:
        return cls(fmt, "nan", 0, fmt.maximum_exponent + 1)

    @property
    def is_zero(self) -> bool:
        return self.kind == "finite" and self.significand == 0

    @property
    def is_subnormal(self) -> bool:
        return (self.kind == "finite" and self.significand != 0
                and self.exponent == self.format.minimum_exponent
                and abs(self.significand) < self.format.minimum_normal_significand)

    @property
    def is_normal(self) -> bool:
        return (self.kind == "finite" and self.significand != 0
                and abs(self.significand) >= self.format.minimum_normal_significand)

    @property
    def field_trits(self) -> tuple[int, ...]:
        return (
            *balanced_digits(self.exponent, self.format.exponent_width),
            *balanced_digits(self.significand, self.format.precision),
        )

    @property
    def exact_rational(self) -> Fraction:
        if self.kind != "finite":
            raise ValueError("Nonfinite values do not have rational values.")
        power = self.exponent - (self.format.precision - 1)
        if power >= 0:
            return Fraction(self.significand * 3**power, 1)
        return Fraction(self.significand, 3**(-power))

    @property
    def packed_f27_integer(self) -> int:
        if self.format.field_trit_count != PROTECTED_WORD_TRITS:
            raise ValueError("Only exact F27 field layouts pack into one protected word.")
        return digits_to_integer(self.field_trits)

    @property
    def equality_key(self) -> tuple[object, ...]:
        return (self.format, self.kind, self.exponent, self.significand, self.field_trits)

    def as_json(self) -> dict[str, Any]:
        result: dict[str, Any] = {
            "format": self.format.name,
            "kind": self.kind,
            "significand": str(self.significand),
            "exponent": self.exponent,
            "field_trits": "".join("+" if digit == 1 else "-" if digit == -1 else "0"
                                   for digit in self.field_trits),
        }
        if self.kind == "finite":
            result["exact_rational"] = {
                "significand": str(self.significand),
                "power_of_three": self.exponent - (self.format.precision - 1),
            }
        return result


def decode_fields(fmt: FloatFormat, field_trits: Iterable[int]) -> FloatEncoding:
    digits = tuple(field_trits)
    if len(digits) != fmt.field_trit_count:
        raise InvalidFloatEncoding("Encoded field width does not match tf<P,E>.")
    if any(type(digit) is not int or digit not in (-1, 0, 1) for digit in digits):
        raise InvalidFloatEncoding("Encoded fields contain a non-trit.")
    exponent = digits_to_integer(digits[:fmt.exponent_width])
    significand = digits_to_integer(digits[fmt.exponent_width:])
    if exponent == fmt.maximum_exponent + 1:
        if significand == fmt.maximum_significand:
            return FloatEncoding.infinity(fmt, 1)
        if significand == -fmt.maximum_significand:
            return FloatEncoding.infinity(fmt, -1)
        if significand == 0:
            return FloatEncoding.nan(fmt)
        raise InvalidFloatEncoding("Reserved special exponent/significand combination.")
    return FloatEncoding.finite(fmt, significand, exponent)


def decode_f27_word(fmt: FloatFormat, packed_word: int) -> FloatEncoding:
    if fmt.field_trit_count != PROTECTED_WORD_TRITS:
        raise ValueError("The current VM codec only accepts P+E=27.")
    return decode_fields(fmt, balanced_digits(packed_word, PROTECTED_WORD_TRITS))


def protected_payload(value: FloatEncoding) -> tuple[int, ...] | None:
    """Return exact nonzero field data; None is the array-only all-zero sentinel."""
    return None if value.is_zero else value.field_trits


@dataclass
class _SemanticArray:
    format: FloatFormat
    values: list[FloatEncoding]
    capacity: int
    fixed: bool


class FloatArraySemanticOracle:
    """Observable reference: aliases share one list; snapshots copy its values."""

    def __init__(self) -> None:
        self.bindings: dict[str, _SemanticArray] = {}

    def create(self, name: str, fmt: FloatFormat, values: Iterable[FloatEncoding],
               capacity: int, fixed: bool) -> None:
        self._new_name(name)
        items = list(values)
        if type(capacity) is not int or capacity < len(items):
            raise ValueError("Capacity must be at least the initial length.")
        if any(value.format != fmt for value in items):
            raise ValueError("Array values must match its exact tf<P,E> type.")
        self.bindings[name] = _SemanticArray(fmt, items, capacity, fixed)

    def alias(self, destination: str, source: str) -> None:
        self._new_name(destination)
        self.bindings[destination] = self.bindings[source]

    def snapshot(self, destination: str, source: str) -> None:
        self._new_name(destination)
        source_array = self.bindings[source]
        self.bindings[destination] = _SemanticArray(
            source_array.format, source_array.values.copy(),
            source_array.capacity, source_array.fixed)

    def read(self, name: str, index: int) -> FloatEncoding:
        array = self.bindings[name]
        if index < 0 or index >= len(array.values):
            raise IndexError(index)
        return array.values[index]

    def write(self, name: str, index: int, value: FloatEncoding) -> None:
        array = self.bindings[name]
        if value.format != array.format:
            raise ValueError("Float array stores require an exact matching format.")
        if index < 0 or index >= len(array.values):
            raise IndexError(index)
        array.values[index] = value

    def release(self, name: str) -> None:
        del self.bindings[name]

    def visible(self) -> dict[str, list[dict[str, Any]]]:
        return {
            name: [value.as_json() for value in self.bindings[name].values]
            for name in sorted(self.bindings)
        }

    def _new_name(self, name: str) -> None:
        if name in self.bindings:
            raise ValueError(f"Binding already exists: {name}")


@dataclass(frozen=True)
class _Allocation:
    identifier: int
    start: int
    size: int
    kind: str


@dataclass
class _Identity:
    allocation: int
    references: int
    backing: int


@dataclass
class _Backing:
    allocation: int
    format: FloatFormat
    length: int
    capacity: int
    fixed: bool
    owners: int
    cells: list[FloatEncoding | None]


@dataclass(frozen=True)
class _Placement:
    identifier: int
    start: int
    size: int


class AllocationFailure(RuntimeError):
    def __init__(self, reason: str) -> None:
        self.reason = reason
        super().__init__(reason)


class FloatArrayArchitectureModel:
    """Independent extent/page model for identity ownership and transactional COW."""

    def __init__(self, logical_words: int = 4096, page_words: int = 729,
                 physical_frames: int = 64, identifier_count: int = 128) -> None:
        if logical_words <= 0 or page_words <= 0 or physical_frames < 0 or identifier_count < 0:
            raise ValueError("Invalid modeled heap geometry.")
        self.logical_words = logical_words
        self.page_words = page_words
        self.physical_frames = physical_frames
        self.free_extents = [(0, logical_words)]
        self.free_identifiers = set(range(identifier_count))
        self.allocations: dict[int, _Allocation] = {}
        self.identities: dict[int, _Identity] = {}
        self.backings: dict[int, _Backing] = {}
        self.names: dict[str, int] = {}
        self.external: dict[str, int] = {}
        self.external_values: dict[int, dict[int, int]] = {}
        self.page_owners: dict[int, int] = {}
        self.resident_pages: set[int] = set()
        self.detachment_count = 0

    @property
    def live_words(self) -> int:
        return sum(allocation.size for allocation in self.allocations.values())

    @property
    def live_allocations(self) -> int:
        return len(self.allocations)

    def create(self, name: str, fmt: FloatFormat, values: Iterable[FloatEncoding],
               capacity: int, fixed: bool = False) -> None:
        self._new_name(name)
        items = list(values)
        if type(capacity) is not int or capacity < len(items):
            raise ValueError("Capacity must be at least the initial length.")
        if any(value.format != fmt for value in items):
            raise ValueError("Array values must match its exact tf<P,E> type.")
        element_words = fmt.minimum_packed_words
        backing_size = BACKING_HEADER_WORDS + capacity * element_words
        plan = self._plan_allocations((backing_size, IDENTITY_HEADER_WORDS))
        cells: list[FloatEncoding | None] = [None] * capacity
        for index, value in enumerate(items):
            if not value.is_zero:
                cells[index] = value
        writes: list[tuple[int, int]] = [(0, 0), (0, 3), (1, 0), (1, 1)]
        if len(items):
            writes.append((0, 1))
        if capacity:
            writes.append((0, 2))
        for index, value in enumerate(cells[:len(items)]):
            if value is not None:
                writes.extend((0, BACKING_HEADER_WORDS + index * element_words + word)
                              for word in range(element_words))
        pages = self._preflight_pages(plan, writes)
        identifiers = self._commit_allocations(plan, ("backing", "identity"), pages)
        backing_id, identity_id = identifiers
        self.backings[backing_id] = _Backing(
            backing_id, fmt, len(items), capacity, fixed, 1, cells)
        self.identities[identity_id] = _Identity(identity_id, 1, backing_id)
        self.names[name] = identity_id
        self.check_invariants()

    def alias(self, destination: str, source: str) -> None:
        self._new_name(destination)
        identity = self._identity(source)
        identity.references += 1
        self.names[destination] = self.names[source]
        self.check_invariants()

    def snapshot(self, destination: str, source: str) -> None:
        self._new_name(destination)
        identity = self._identity(source)
        backing = self.backings[identity.backing]
        plan = self._plan_allocations((IDENTITY_HEADER_WORDS,))
        writes = [(0, 0), (0, 1)]
        existing = [self.allocations[backing.allocation].start]
        pages = self._preflight_pages(plan, writes, existing)
        new_identity_id, = self._commit_allocations(plan, ("identity",), pages)
        self.identities[new_identity_id] = _Identity(new_identity_id, 1, identity.backing)
        backing.owners += 1
        self.names[destination] = new_identity_id
        self.check_invariants()

    def read(self, name: str, index: int) -> FloatEncoding:
        backing = self._backing(name)
        if index < 0 or index >= backing.length:
            raise IndexError(index)
        value = backing.cells[index]
        return FloatEncoding.zero(backing.format) if value is None else value

    def write(self, name: str, index: int, value: FloatEncoding) -> None:
        identity = self._identity(name)
        backing = self.backings[identity.backing]
        if value.format != backing.format:
            raise ValueError("Float array stores require an exact matching format.")
        if index < 0 or index >= backing.length:
            raise IndexError(index)
        cells = backing.cells.copy()
        cells[index] = None if value.is_zero else value
        allocation = self.allocations[backing.allocation]
        element_words = backing.format.minimum_packed_words
        if backing.owners == 1:
            addresses = [allocation.start + BACKING_HEADER_WORDS + index * element_words + word
                         for word in range(element_words)]
            pages = self._preflight_existing_pages(addresses)
            self.resident_pages.update(pages)
            backing.cells = cells
            self.check_invariants()
            return

        replacement_size = BACKING_HEADER_WORDS + backing.capacity * element_words
        plan = self._plan_allocations((replacement_size,))
        writes = [(0, 0), (0, 3)]
        if backing.length:
            writes.append((0, 1))
        if backing.capacity:
            writes.append((0, 2))
        for cell_index, cell in enumerate(cells[:backing.length]):
            if cell is not None:
                writes.extend((0, BACKING_HEADER_WORDS + cell_index * element_words + word)
                              for word in range(element_words))
        identity_address = self.allocations[identity.allocation].start + 1
        old_backing_address = allocation.start
        pages = self._preflight_pages(plan, writes, [identity_address, old_backing_address])
        replacement_id, = self._commit_allocations(plan, ("backing",), pages)
        replacement = _Backing(replacement_id, backing.format, backing.length,
                               backing.capacity, backing.fixed, 1, cells)
        identity.backing = replacement_id
        backing.owners -= 1
        self.backings[replacement_id] = replacement
        self.detachment_count += 1
        if backing.owners == 0:
            del self.backings[backing.allocation]
            self._free_allocation(backing.allocation)
        self.check_invariants()

    def release(self, name: str) -> None:
        identity_id = self.names.pop(name)
        identity = self.identities[identity_id]
        if identity.references > 1:
            identity.references -= 1
            self.check_invariants()
            return
        del self.identities[identity_id]
        backing = self.backings[identity.backing]
        backing.owners -= 1
        self._free_allocation(identity.allocation)
        if backing.owners == 0:
            del self.backings[backing.allocation]
            self._free_allocation(backing.allocation)
        self.check_invariants()

    def reserve_external(self, name: str, words: int) -> None:
        if name in self.external or name in self.names:
            raise ValueError(f"Allocation name already exists: {name}")
        plan = self._plan_allocations((words,))
        identifier, = self._commit_allocations(plan, ("external",), set())
        self.external[name] = identifier
        self.external_values[identifier] = {}
        self.check_invariants()

    def write_external(self, name: str, offset: int, value: int) -> None:
        identifier = self.external[name]
        allocation = self.allocations[identifier]
        if offset < 0 or offset >= allocation.size:
            raise ValueError("External write is out of bounds.")
        address = allocation.start + offset
        pages = self._preflight_existing_pages([address])
        self.resident_pages.update(pages)
        self.external_values[identifier][offset] = value
        self.check_invariants()

    def release_external(self, name: str) -> None:
        identifier = self.external.pop(name)
        self.external_values.pop(identifier)
        self._free_allocation(identifier)
        self.check_invariants()

    def architecture_state(self) -> dict[str, Any]:
        identity_groups = self._groups(self.names)
        name_to_backing = {name: self._identity(name).backing for name in self.names}
        backing_groups = self._groups(name_to_backing)
        identity_counts = {
            group[0]: self._identity(group[0]).references for group in identity_groups
        }
        backing_counts = {
            group[0]: self.backings[name_to_backing[group[0]]].owners
            for group in backing_groups
        }
        metadata: dict[str, Any] = {}
        for name in sorted(self.names):
            backing = self._backing(name)
            tag = backing.format.protected_tag
            metadata[name] = {
                "format": backing.format.name,
                "length": backing.length,
                "capacity": backing.capacity,
                "fixed": backing.fixed,
                "element_words": backing.format.minimum_packed_words,
                "existing_protected_tag": tag,
                "signed_tag_if_registered": None if tag is None else (-tag if backing.fixed else tag),
            }
        contents = {}
        for group in backing_groups:
            backing = self.backings[name_to_backing[group[0]]]
            contents[group[0]] = [
                None if cell is None else {
                    "kind": cell.kind,
                    "exponent": cell.exponent,
                    "significand": str(cell.significand),
                    "field_trits": "".join("+" if d == 1 else "-" if d == -1 else "0"
                                           for d in cell.field_trits),
                }
                for cell in backing.cells[:backing.length]
            ]
        counts: dict[str, int] = {}
        for allocation in self.allocations.values():
            counts[allocation.kind] = counts.get(allocation.kind, 0) + 1
        return {
            "identity_equivalence_groups": identity_groups,
            "backing_sharing_groups": backing_groups,
            "identity_reference_counts": identity_counts,
            "backing_reference_counts": backing_counts,
            "array_metadata": metadata,
            "backing_payload_encodings": contents,
            "detachment_count": self.detachment_count,
            "allocation_counts": dict(sorted(counts.items())),
            "live_allocations": self.live_allocations,
            "live_words": self.live_words,
            "free_words": sum(size for _, size in self.free_extents),
            "free_extents": [list(extent) for extent in self.free_extents],
            "free_identifier_count": len(self.free_identifiers),
            "resident_frame_count": len(self.resident_pages),
            "resident_pages": sorted(self.resident_pages),
        }

    def fingerprint(self) -> tuple[Any, ...]:
        allocations = tuple(sorted(
            (item.identifier, item.start, item.size, item.kind)
            for item in self.allocations.values()
        ))
        identities = tuple(sorted(
            (identifier, item.references, item.backing)
            for identifier, item in self.identities.items()
        ))
        backings = tuple(sorted(
            (identifier, item.format.precision, item.format.exponent_width, item.length,
             item.capacity, item.fixed, item.owners,
             tuple(None if cell is None else cell.equality_key for cell in item.cells))
            for identifier, item in self.backings.items()
        ))
        return (
            tuple(self.free_extents), tuple(sorted(self.free_identifiers)), allocations,
            identities, backings, tuple(sorted(self.names.items())),
            tuple(sorted(self.external.items())),
            tuple(sorted((key, tuple(sorted(value.items()))) for key, value in self.external_values.items())),
            tuple(sorted(self.page_owners.items())), tuple(sorted(self.resident_pages)),
            self.detachment_count,
        )

    def check_invariants(self) -> None:
        extents = sorted((item.start, item.start + item.size) for item in self.allocations.values())
        free = sorted((start, start + size) for start, size in self.free_extents)
        partition = sorted([*extents, *free])
        if (not partition or partition[0][0] != 0 or partition[-1][1] != self.logical_words
                or any(left[1] != right[0] for left, right in zip(partition, partition[1:]))):
            raise AssertionError("Logical address space is not fully partitioned.")
        if sum(item.size for item in self.allocations.values()) + sum(
            size for _, size in self.free_extents
        ) != self.logical_words:
            raise AssertionError("Logical word accounting mismatch.")
        expected_page_owners: dict[int, int] = {}
        for item in self.allocations.values():
            for page in range(item.start // self.page_words,
                              (item.start + item.size - 1) // self.page_words + 1):
                expected_page_owners[page] = expected_page_owners.get(page, 0) + 1
        if expected_page_owners != self.page_owners:
            raise AssertionError("Page owners disagree with live extents.")
        if not self.resident_pages <= self.page_owners.keys():
            raise AssertionError("Resident page has no logical owner.")
        if len(self.resident_pages) > self.physical_frames:
            raise AssertionError("Physical frame limit exceeded.")

        identity_refs: dict[int, int] = {}
        backing_refs: dict[int, int] = {}
        for name, identifier in self.names.items():
            identity = self.identities.get(identifier)
            if identity is None:
                raise AssertionError(f"Binding {name} has a stale identity.")
            identity_refs[identifier] = identity_refs.get(identifier, 0) + 1
        for identifier, identity in self.identities.items():
            if identity.references != identity_refs.get(identifier, 0):
                raise AssertionError("Identity reference count mismatch.")
            backing = self.backings.get(identity.backing)
            if backing is None:
                raise AssertionError("Identity points to a stale backing.")
            backing_refs[identity.backing] = backing_refs.get(identity.backing, 0) + 1
        for identifier, backing in self.backings.items():
            if backing.owners != backing_refs.get(identifier, 0):
                raise AssertionError("Backing owner count mismatch.")
            if backing.length < 0 or backing.length > backing.capacity:
                raise AssertionError("Invalid backing length or capacity.")
            if len(backing.cells) != backing.capacity:
                raise AssertionError("Backing capacity does not match cell storage.")
            for value in backing.cells[:backing.length]:
                if value is not None and value.format != backing.format:
                    raise AssertionError("Stored float encoding has a mismatched format.")
        if set(self.external.values()) & set(self.names.values()):
            raise AssertionError("External allocation was used as an array identity.")

    def _identity(self, name: str) -> _Identity:
        return self.identities[self.names[name]]

    def _backing(self, name: str) -> _Backing:
        return self.backings[self._identity(name).backing]

    def _plan_allocations(self, sizes: tuple[int, ...]) -> tuple[_Placement, ...]:
        if not sizes or any(type(size) is not int or size <= 0 for size in sizes):
            raise ValueError("Allocation sizes must be positive integers.")
        if len(self.free_identifiers) < len(sizes):
            raise AllocationFailure("identifier_exhaustion")
        extents = list(self.free_extents)
        placements = []
        total_free = sum(size for _, size in self.free_extents)
        for size in sizes:
            for index, (start, available) in enumerate(extents):
                if size <= available:
                    placements.append(_Placement(-1, start, size))
                    if size == available:
                        del extents[index]
                    else:
                        extents[index] = (start + size, available - size)
                    break
            else:
                reason = "logical_exhaustion" if total_free < sum(sizes) else "fragmentation"
                raise AllocationFailure(reason)
        identifiers = sorted(self.free_identifiers)[:len(sizes)]
        return tuple(_Placement(identifier, placement.start, placement.size)
                     for identifier, placement in zip(identifiers, placements))

    def _preflight_pages(self, placements: tuple[_Placement, ...],
                         writes: Iterable[tuple[int, int]],
                         existing_addresses: Iterable[int] = ()) -> set[int]:
        needed_pages = {
            (placements[index].start + offset) // self.page_words
            for index, offset in writes
        }
        needed_pages.update(address // self.page_words for address in existing_addresses)
        new_pages = needed_pages - self.resident_pages
        if len(new_pages) > self.physical_frames - len(self.resident_pages):
            raise AllocationFailure("physical_frame_exhaustion")
        return needed_pages

    def _preflight_existing_pages(self, addresses: Iterable[int]) -> set[int]:
        pages = {address // self.page_words for address in addresses}
        if len(pages - self.resident_pages) > self.physical_frames - len(self.resident_pages):
            raise AllocationFailure("physical_frame_exhaustion")
        return pages

    def _commit_allocations(self, placements: tuple[_Placement, ...],
                            kinds: tuple[str, ...], pages: set[int]) -> tuple[int, ...]:
        if len(placements) != len(kinds):
            raise AssertionError("Allocation plan and kinds disagree.")
        for placement, kind in zip(placements, kinds):
            self._consume_extent(placement.start, placement.size)
            self.free_identifiers.remove(placement.identifier)
            self.allocations[placement.identifier] = _Allocation(
                placement.identifier, placement.start, placement.size, kind)
            for page in range(placement.start // self.page_words,
                              (placement.start + placement.size - 1) // self.page_words + 1):
                self.page_owners[page] = self.page_owners.get(page, 0) + 1
        self.resident_pages.update(pages)
        return tuple(item.identifier for item in placements)

    def _free_allocation(self, identifier: int) -> None:
        item = self.allocations.pop(identifier)
        for page in range(item.start // self.page_words,
                          (item.start + item.size - 1) // self.page_words + 1):
            owners = self.page_owners[page] - 1
            if owners:
                self.page_owners[page] = owners
            else:
                del self.page_owners[page]
                self.resident_pages.discard(page)
        self.free_identifiers.add(identifier)
        self.free_extents.append((item.start, item.size))
        self.free_extents.sort()
        merged: list[tuple[int, int]] = []
        for start, size in self.free_extents:
            if merged and merged[-1][0] + merged[-1][1] == start:
                previous_start, previous_size = merged[-1]
                merged[-1] = (previous_start, previous_size + size)
            else:
                merged.append((start, size))
        self.free_extents = merged

    def _consume_extent(self, start: int, size: int) -> None:
        for index, (free_start, free_size) in enumerate(self.free_extents):
            if free_start <= start and start + size <= free_start + free_size:
                replacement = []
                if free_start < start:
                    replacement.append((free_start, start - free_start))
                if start + size < free_start + free_size:
                    replacement.append((start + size, free_start + free_size - start - size))
                self.free_extents[index:index + 1] = replacement
                return
        raise AssertionError("Planned extent was no longer free.")

    def _new_name(self, name: str) -> None:
        if name in self.names or name in self.external:
            raise ValueError(f"Name already exists: {name}")

    @staticmethod
    def _groups(mapping: dict[str, int]) -> list[list[str]]:
        groups: dict[int, list[str]] = {}
        for name, identifier in mapping.items():
            groups.setdefault(identifier, []).append(name)
        return sorted((sorted(names) for names in groups.values()), key=lambda names: names[0])
