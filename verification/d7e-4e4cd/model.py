"""Independent protected-array bulk-operation and growth reference model.

The model stores reference counts, lengths, capacities, tags and identity
links in modeled heap words.  It intentionally has no VM adapter and does not
mirror production classes or call production code.
"""

from __future__ import annotations

from collections import Counter
from dataclasses import dataclass
from fractions import Fraction
from typing import Any, Iterable


WORD_TRITS = 27
WORD_MAX = (3**WORD_TRITS - 1) // 2
HANDLE_IDENTIFIER_COUNT = 3**12
HANDLE_GENERATION_RADIX = 3**15
HANDLE_MAX_GENERATION = HANDLE_GENERATION_RADIX - 1
IDENTITY_WORDS = 2
BACKING_HEADER_WORDS = 4
STRING_HEADER_WORDS = 4
STRING_ARRAY_TAG = 82
STRING_OBJECT_TAG = 83
STRING_UNITS_PER_WORD = 3
UTF9T_PAYLOAD_RADIX = 6561
UTF9T_UNIT_RADIX = 19683
UTF9T_PAYLOAD_BIAS = 3280


class Reject(RuntimeError):
    """A modeled guest rejection, with a stable machine-readable category."""

    def __init__(self, reason: str) -> None:
        self.reason = reason
        super().__init__(reason)


@dataclass(frozen=True, order=True)
class Handle:
    identifier: int
    generation: int


def _centered(value: int, radix: int) -> int:
    return value - radix if value > radix // 2 else value


def pack_handle(handle: Handle) -> int:
    if (type(handle.identifier) is not int or
            type(handle.generation) is not int or
            not 0 <= handle.identifier < HANDLE_IDENTIFIER_COUNT or
            not 1 <= handle.generation <= HANDLE_MAX_GENERATION):
        raise ValueError("Handle fields are outside the packed handle domain.")
    word = (
        _centered(handle.generation, HANDLE_GENERATION_RADIX) *
        HANDLE_IDENTIFIER_COUNT +
        _centered(handle.identifier, HANDLE_IDENTIFIER_COUNT)
    )
    if not -WORD_MAX <= word <= WORD_MAX:
        raise ValueError("Packed handle does not fit one architectural word.")
    return word


def unpack_handle(word: int) -> Handle:
    if type(word) is not int or not -WORD_MAX <= word <= WORD_MAX:
        raise ValueError("Packed handle word is invalid.")

    def trunc_division(numerator: int, denominator: int) -> tuple[int, int]:
        quotient = abs(numerator) // denominator
        if numerator < 0:
            quotient = -quotient
        return quotient, numerator - quotient * denominator

    _, centered_identifier = trunc_division(word, HANDLE_IDENTIFIER_COUNT)
    if centered_identifier > HANDLE_IDENTIFIER_COUNT // 2:
        centered_identifier -= HANDLE_IDENTIFIER_COUNT
    if centered_identifier < -(HANDLE_IDENTIFIER_COUNT // 2):
        centered_identifier += HANDLE_IDENTIFIER_COUNT
    centered_generation, remainder = trunc_division(
        word - centered_identifier, HANDLE_IDENTIFIER_COUNT)
    if remainder:
        raise ValueError("Packed handle fields are not canonical.")
    identifier = (centered_identifier + HANDLE_IDENTIFIER_COUNT
                  if centered_identifier < 0 else centered_identifier)
    generation = (centered_generation + HANDLE_GENERATION_RADIX
                  if centered_generation < 0 else centered_generation)
    handle = Handle(identifier, generation)
    if pack_handle(handle) != word:
        raise ValueError("Packed handle word is not canonical.")
    return handle


@dataclass(frozen=True)
class FloatValue:
    """Exact F27 fields; no host binary floating-point value is used."""

    precision: int
    exponent_width: int
    kind: str
    significand: int
    exponent: int

    @staticmethod
    def fmt(precision: int, exponent_width: int) -> tuple[int, int]:
        if (precision, exponent_width) not in ((18, 9), (21, 6)):
            raise ValueError("Only the two registered F27 formats are modeled.")
        return precision, exponent_width

    @classmethod
    def finite(cls, precision: int, exponent_width: int, significand: int,
               exponent: int) -> FloatValue:
        value = cls(precision, exponent_width, "finite", significand, exponent)
        validate_float(value)
        return value

    @classmethod
    def zero(cls, precision: int, exponent_width: int) -> FloatValue:
        emin = -((3**exponent_width - 1) // 2)
        return cls.finite(precision, exponent_width, 0, emin)

    @classmethod
    def infinity(cls, precision: int, exponent_width: int, sign: int) -> FloatValue:
        if sign not in (-1, 1):
            raise ValueError("Infinity sign must be -1 or +1.")
        maximum = (3**precision - 1) // 2
        reserved_exponent = (3**exponent_width - 1) // 2
        return cls(precision, exponent_width,
                   "positive_infinity" if sign > 0 else "negative_infinity",
                   sign * maximum, reserved_exponent)

    @classmethod
    def nan(cls, precision: int, exponent_width: int) -> FloatValue:
        emax = (3**exponent_width - 1) // 2 - 1
        return cls(precision, exponent_width, "nan", 0, emax + 1)

    @property
    def is_zero(self) -> bool:
        return self.kind == "finite" and self.significand == 0

    @property
    def exact_rational(self) -> Fraction:
        if self.kind != "finite":
            raise ValueError("Nonfinite values have no rational value.")
        power = self.exponent - self.precision + 1
        if power >= 0:
            return Fraction(self.significand * 3**power, 1)
        return Fraction(self.significand, 3**(-power))


def _float_bounds(precision: int, exponent_width: int) -> tuple[int, int, int, int]:
    maximum_significand = (3**precision - 1) // 2
    minimum_normal = (3 ** (precision - 1) + 1) // 2
    minimum_exponent = -((3**exponent_width - 1) // 2)
    maximum_exponent = -minimum_exponent - 1
    return maximum_significand, minimum_normal, minimum_exponent, maximum_exponent


def validate_float(value: FloatValue) -> None:
    FloatValue.fmt(value.precision, value.exponent_width)
    maximum, minimum_normal, emin, emax = _float_bounds(
        value.precision, value.exponent_width)
    if type(value.significand) is not int or type(value.exponent) is not int:
        raise ValueError("Float fields must be integers.")
    if value.kind == "finite":
        if not emin <= value.exponent <= emax:
            raise ValueError("Finite exponent outside the format.")
        if abs(value.significand) > maximum:
            raise ValueError("Significand outside the format.")
        if value.significand == 0 and value.exponent != emin:
            raise ValueError("Zero must use the minimum exponent.")
        if (value.significand != 0 and value.exponent != emin and
                abs(value.significand) < minimum_normal):
            raise ValueError("Subnormal values require the minimum exponent.")
        return
    if value.exponent != emax + 1:
        raise ValueError("Special values require the reserved exponent.")
    if value.kind == "positive_infinity" and value.significand == maximum:
        return
    if value.kind == "negative_infinity" and value.significand == -maximum:
        return
    if value.kind == "nan" and value.significand == 0:
        return
    raise ValueError("Invalid F27 special-value fields.")


def _balanced_digits(value: int, width: int) -> tuple[int, ...]:
    limit = (3**width - 1) // 2
    if type(value) is not int or not -limit <= value <= limit:
        raise ValueError("Integer does not fit the balanced-ternary width.")
    out: list[int] = []
    remaining = value
    for _ in range(width):
        remaining, digit = divmod(remaining, 3)
        if digit == 2:
            digit = -1
            remaining += 1
        out.append(digit)
    if remaining:
        raise AssertionError("Balanced-ternary carry escaped the field.")
    return tuple(reversed(out))


def _digits_value(digits: Iterable[int]) -> int:
    result = 0
    for digit in digits:
        result = result * 3 + digit
    return result


def encode_float_word(value: FloatValue) -> int:
    validate_float(value)
    if value.is_zero:
        return 0  # protected-array-only whole-element sentinel
    return value.exponent * 3**value.precision + value.significand


def decode_float_word(precision: int, exponent_width: int, word: int) -> FloatValue:
    FloatValue.fmt(precision, exponent_width)
    if type(word) is not int:
        raise ValueError("F27 word must be an integer.")
    if word == 0:
        return FloatValue.zero(precision, exponent_width)
    digits = _balanced_digits(word, WORD_TRITS)
    exponent = _digits_value(digits[:exponent_width])
    significand = _digits_value(digits[exponent_width:])
    maximum, _, _, emax = _float_bounds(precision, exponent_width)
    if exponent == emax + 1:
        if significand == maximum:
            value = FloatValue(precision, exponent_width, "positive_infinity",
                              significand, exponent)
        elif significand == -maximum:
            value = FloatValue(precision, exponent_width, "negative_infinity",
                              significand, exponent)
        elif significand == 0:
            value = FloatValue(precision, exponent_width, "nan", 0, exponent)
        else:
            raise ValueError("Invalid special F27 encoding.")
    else:
        value = FloatValue(precision, exponent_width, "finite", significand, exponent)
    validate_float(value)
    return value


@dataclass(frozen=True)
class ElementType:
    name: str
    category: str
    width_words: int
    tag: int | None
    parameter: int | tuple[int, int] | None = None
    registered: bool = True

    def validate(self, value: Any) -> None:
        if self.category == "integer":
            maximum = (3**int(self.parameter) - 1) // 2
            if type(value) is not int or not -maximum <= value <= maximum:
                raise ValueError(f"{value!r} is outside {self.name}.")
        elif self.category == "trit":
            if type(value) is not int or value not in (-1, 0, 1):
                raise ValueError(f"{value!r} is not a trit.")
        elif self.category == "bool":
            if type(value) is not bool:
                raise ValueError(f"{value!r} is not bool.")
        elif self.category == "char":
            if (type(value) is not str or len(value) != 1 or
                    0xD800 <= ord(value) <= 0xDFFF):
                raise ValueError(f"{value!r} is not one Unicode scalar.")
        elif self.category == "float":
            if not isinstance(value, FloatValue) or (
                    value.precision, value.exponent_width) != self.parameter:
                raise ValueError(f"Value does not match {self.name}.")
            validate_float(value)
        elif self.category == "opaque":
            if (not isinstance(value, tuple) or len(value) != self.width_words or
                    any(type(word) is not int or not -WORD_MAX <= word <= WORD_MAX
                        for word in value)):
                raise ValueError(f"Opaque value must contain {self.width_words} words.")
        elif self.category == "string":
            if value is not None and not isinstance(value, Handle):
                raise ValueError("String-array cells must be empty or string handles.")
        else:
            raise AssertionError(self.category)

    def encode(self, value: Any) -> tuple[Any, ...]:
        self.validate(value)
        if self.category == "bool":
            return (int(value),)
        if self.category == "char":
            return (ord(value),)
        if self.category == "float":
            return (encode_float_word(value),)
        if self.category == "string":
            return (0,) if value is None else (pack_handle(value),)
        if self.category == "opaque":
            return value
        return (value,)

    def decode(self, words: tuple[Any, ...]) -> Any:
        if len(words) != self.width_words:
            raise ValueError("Stored element width does not match its type.")
        if self.category == "bool":
            if type(words[0]) is not int or words[0] not in (0, 1):
                raise ValueError("Invalid protected Boolean encoding.")
            return bool(words[0])
        if self.category == "char":
            if type(words[0]) is not int:
                raise ValueError("Invalid character encoding.")
            value = chr(words[0])
            self.validate(value)
            return value
        if self.category == "float":
            return decode_float_word(*self.parameter, words[0])
        if self.category == "string":
            value = None if not words or words[0] == 0 else unpack_handle(words[0])
            self.validate(value)
            return value
        if self.category == "opaque":
            self.validate(words)
            return words
        value = words[0]
        self.validate(value)
        return value


INTEGER_TYPES = tuple(
    ElementType(f"ti<{width}>", "integer", 1, width, width)
    for width in range(1, 28)
)
TRIT = ElementType("trit", "trit", 1, 28)
BOOL = ElementType("bool", "bool", 1, 29)
FLOAT_18_9 = ElementType("tf<18,9>", "float", 1, 30, (18, 9))
FLOAT_21_6 = ElementType("tf<21,6>", "float", 1, 31, (21, 6))
CHAR = ElementType("char", "char", 1, 81)
STRING = ElementType("string", "string", 1, STRING_ARRAY_TAG)
REGISTERED_SCALAR_TYPES = (
    *INTEGER_TYPES, TRIT, BOOL, FLOAT_18_9, FLOAT_21_6, CHAR,
)
OPAQUE_2 = ElementType("test-only opaque/2-word", "opaque", 2, None, registered=False)
OPAQUE_3 = ElementType("test-only opaque/3-word", "opaque", 3, None, registered=False)
ALL_MODEL_TYPES = (*REGISTERED_SCALAR_TYPES, STRING, OPAQUE_2, OPAQUE_3)
TYPE_BY_NAME = {item.name: item for item in ALL_MODEL_TYPES}
TYPE_BY_PROTECTED_TAG = {
    item.tag: item for item in ALL_MODEL_TYPES if item.tag is not None
}


def _utf9t_units(text: str) -> tuple[int, ...]:
    units: list[int] = []
    for char in text:
        scalar = ord(char)
        if 0xD800 <= scalar <= 0xDFFF:
            raise ValueError("Text contains an unpaired surrogate.")
        if scalar < UTF9T_PAYLOAD_RADIX:
            units.append(scalar - UTF9T_PAYLOAD_BIAS)
        else:
            units.append(UTF9T_PAYLOAD_RADIX + scalar // UTF9T_PAYLOAD_RADIX -
                         UTF9T_PAYLOAD_BIAS)
            units.append(-UTF9T_PAYLOAD_RADIX + scalar % UTF9T_PAYLOAD_RADIX -
                         UTF9T_PAYLOAD_BIAS)
    return tuple(units)


def _pack_utf9t(text: str) -> tuple[int, ...]:
    units = _utf9t_units(text)
    words = []
    for start in range(0, len(units), STRING_UNITS_PER_WORD):
        chunk = units[start:start + STRING_UNITS_PER_WORD]
        value = sum(unit * UTF9T_UNIT_RADIX**index for index, unit in enumerate(chunk))
        words.append(value)
    return tuple(words)


def _unpack_utf9t(words: Iterable[int], unit_count: int,
                   character_count: int) -> str:
    units: list[int] = []
    for word in words:
        if type(word) is not int or not -WORD_MAX <= word <= WORD_MAX:
            raise ValueError("UTF-9T payload word is outside the word domain.")
        remaining = word
        for _ in range(STRING_UNITS_PER_WORD):
            remaining, digit = divmod(remaining, UTF9T_UNIT_RADIX)
            if digit > UTF9T_UNIT_RADIX // 2:
                digit -= UTF9T_UNIT_RADIX
                remaining += 1
            units.append(digit)
        if remaining:
            raise ValueError("UTF-9T payload word is out of range.")
    if type(unit_count) is not int or not 0 <= unit_count <= len(units):
        raise ValueError("UTF-9T unit count is invalid.")
    if any(units[unit_count:]):
        raise ValueError("UTF-9T padding units must be zero.")
    output: list[str] = []
    index = 0

    def control_and_payload(unit: int) -> tuple[int, int]:
        if not -9841 <= unit <= 9841:
            raise ValueError("UTF-9T unit is out of range.")
        control = (unit + 9841) // UTF9T_PAYLOAD_RADIX - 1
        payload = unit - control * UTF9T_PAYLOAD_RADIX + UTF9T_PAYLOAD_BIAS
        if control not in (-1, 0, 1) or not 0 <= payload < UTF9T_PAYLOAD_RADIX:
            raise ValueError("UTF-9T unit is invalid.")
        return control, payload

    while index < unit_count:
        first_control, first_payload = control_and_payload(units[index])
        index += 1
        if first_control == 0:
            scalar = first_payload
        elif first_control == 1:
            if index >= unit_count:
                raise ValueError("UTF-9T supplementary scalar is truncated.")
            second_control, second_payload = control_and_payload(units[index])
            index += 1
            if second_control != -1:
                raise ValueError("UTF-9T start unit lacks a continuation.")
            scalar = first_payload * UTF9T_PAYLOAD_RADIX + second_payload
            if scalar < UTF9T_PAYLOAD_RADIX:
                raise ValueError("UTF-9T two-unit encoding is overlong.")
        else:
            raise ValueError("UTF-9T continuation unit has no start.")
        if scalar > 0x10FFFF or 0xD800 <= scalar <= 0xDFFF:
            raise ValueError("UTF-9T scalar is invalid.")
        output.append(chr(scalar))
    if len(output) != character_count:
        raise ValueError("UTF-9T character count is inconsistent.")
    return "".join(output)


@dataclass(frozen=True)
class Allocation:
    handle: Handle
    start: int
    size: int
    kind: str
    element_type: ElementType | None = None


@dataclass
class Metrics:
    successful_operations: int = 0
    rejected_operations: int = 0
    inplace_mutations: int = 0
    cow_detachments: int = 0
    physical_growth_operations: int = 0
    logical_growth_fallbacks: int = 0
    allocation_failures: int = 0
    fragmentation_failures: int = 0
    frame_failures: int = 0
    identifier_failures: int = 0
    allocated_words: int = 0
    reclaimed_words: int = 0
    logical_payload_words_copied: int = 0
    nonzero_architectural_words_copied: int = 0
    peak_live_words: int = 0
    peak_resident_frames: int = 0
    reference_adjustments: int = 0


class HeapModel:
    """Word-, extent-, page-, generation- and reference-aware test model."""

    def __init__(self, logical_words: int = 4096, page_words: int = 729,
                 physical_frames: int = 64, identifier_count: int = 256) -> None:
        if (any(type(value) is not int for value in
                (logical_words, page_words, physical_frames, identifier_count)) or
                logical_words <= 0 or page_words <= 0 or physical_frames < 0 or
                identifier_count < 1):
            raise ValueError("Invalid heap geometry.")
        self.logical_words = logical_words
        self.page_words = page_words
        self.physical_frames = physical_frames
        self.free_extents: list[tuple[int, int]] = [(0, logical_words)]
        self.free_ids = set(range(identifier_count))
        self.generations = [1] * identifier_count
        self.allocations: dict[Handle, Allocation] = {}
        self.cells: dict[int, Any] = {}
        self.page_owners: Counter[int] = Counter()
        self.resident_pages: set[int] = set()
        self.names: dict[str, Handle] = {}
        self.root_strings: set[Handle] = set()
        self.metrics = Metrics()

    @property
    def live_words(self) -> int:
        return sum(item.size for item in self.allocations.values())

    @property
    def free_frames(self) -> int:
        return self.physical_frames - len(self.resident_pages)

    @property
    def unused_capacity_words(self) -> int:
        return sum(
            (allocation.element_type.width_words *
             (self._header_int(allocation.handle, 2) - self._header_int(allocation.handle, 1)))
            for allocation in self.allocations.values()
            if allocation.kind == "backing"
        )

    def _record_peak(self) -> None:
        self.metrics.peak_live_words = max(self.metrics.peak_live_words, self.live_words)
        self.metrics.peak_resident_frames = max(
            self.metrics.peak_resident_frames, len(self.resident_pages))

    def _allocate_handle_plan(self, count: int) -> tuple[Handle, ...]:
        if len(self.free_ids) < count:
            self._fail("identifier_exhaustion")
        ids = sorted(self.free_ids)[:count]
        return tuple(Handle(identifier, self.generations[identifier]) for identifier in ids)

    def _extent_plan(self, sizes: Iterable[int]) -> tuple[int, ...]:
        extents = list(self.free_extents)
        starts = []
        for size in sizes:
            if type(size) is not int or size < 0:
                raise ValueError("Allocation size must be a nonnegative integer.")
            if size == 0:
                starts.append(-1)
                continue
            found = None
            for index, (start, count) in enumerate(extents):
                if count >= size:
                    found = (index, start, count)
                    break
            if found is None:
                available = sum(count for _, count in extents)
                self._fail("logical_exhaustion" if available < size else "fragmentation")
            index, start, count = found
            starts.append(start)
            if count == size:
                del extents[index]
            else:
                extents[index] = (start + size, count - size)
        return tuple(starts)

    def _take_extent(self, start: int, size: int) -> None:
        if size == 0:
            return
        for index, (free_start, count) in enumerate(self.free_extents):
            if free_start <= start and start + size <= free_start + count:
                replacement = []
                if start > free_start:
                    replacement.append((free_start, start - free_start))
                if start + size < free_start + count:
                    replacement.append((start + size, free_start + count - start - size))
                self.free_extents[index:index + 1] = replacement
                return
        raise AssertionError("Planned extent was no longer free.")

    def _allocation_pages(self, start: int, size: int) -> set[int]:
        if size == 0:
            return set()
        return set(range(start // self.page_words,
                         (start + size - 1) // self.page_words + 1))

    def _preflight_frames(self, addresses: Iterable[int]) -> set[int]:
        pages = {address // self.page_words for address in addresses}
        cold = pages - self.resident_pages
        if len(cold) > self.free_frames:
            self._fail("physical_frame_exhaustion")
        return cold

    def _needed_write_addresses(self, writes: dict[int, Any]) -> list[int]:
        return [
            address for address, value in writes.items()
            if not (value is None or value == 0 or
                    isinstance(value, tuple) and all(item == 0 for item in value))
        ]

    def _tag_word(self, element_type: ElementType, fixed: bool) -> Any:
        if element_type.tag is None:
            return ("test-only-opaque-type", element_type.name, bool(fixed))
        return -element_type.tag if fixed else element_type.tag

    def _is_fixed(self, backing: Handle, element_type: ElementType) -> bool:
        decoded_type, fixed = self._decode_backing_tag(backing)
        if decoded_type != element_type:
            raise Reject("type_mismatch")
        return fixed

    def _decode_backing_tag(self, backing: Handle) -> tuple[ElementType, bool]:
        tag = self._read(self._address(backing, 3))
        if type(tag) is int and tag != 0:
            element_type = TYPE_BY_PROTECTED_TAG.get(abs(tag))
            if element_type is None:
                raise Reject("invalid_encoding")
            return element_type, tag < 0
        if (isinstance(tag, tuple) and len(tag) == 3 and
                tag[0] == "test-only-opaque-type" and
                type(tag[1]) is str and type(tag[2]) is bool):
            element_type = TYPE_BY_NAME.get(tag[1])
            if (element_type is None or element_type.category != "opaque" or
                    element_type.registered):
                raise Reject("invalid_encoding")
            return element_type, tag[2]
        raise Reject("invalid_encoding")

    def _commit_allocations(self, starts: tuple[int, ...], sizes: tuple[int, ...],
                            handles: tuple[Handle, ...], kinds: tuple[str, ...],
                            types: tuple[ElementType | None, ...]) -> None:
        for start, size, handle, kind, element_type in zip(
                starts, sizes, handles, kinds, types, strict=True):
            self._take_extent(start, size)
            self.free_ids.remove(handle.identifier)
            allocation = Allocation(handle, start, size, kind, element_type)
            self.allocations[handle] = allocation
            for page in self._allocation_pages(start, size):
                self.page_owners[page] += 1
            self.metrics.allocated_words += size
        self._record_peak()

    def _write(self, address: int, value: Any, *, explicit_zero: bool = False) -> None:
        zero = value is None or value == 0 or (
            isinstance(value, tuple) and all(item == 0 for item in value))
        page = address // self.page_words
        if not zero or explicit_zero:
            self.resident_pages.add(page)
        if zero:
            self.cells.pop(address, None)
        else:
            self.cells[address] = value
        self._record_peak()

    def _read(self, address: int) -> Any:
        return self.cells.get(address, 0)

    def _header_int(self, handle: Handle, offset: int) -> int:
        value = self._read(self._address(handle, offset))
        if type(value) is not int:
            raise Reject("invalid_encoding")
        return value

    def _address(self, handle: Handle, offset: int = 0) -> int:
        allocation = self.allocations.get(handle)
        if allocation is None:
            raise Reject("invalid_handle")
        if offset < 0 or offset >= allocation.size:
            raise Reject("invalid_handle")
        return allocation.start + offset

    def _linked_handle(self, parent: Handle, offset: int) -> Handle:
        try:
            target = unpack_handle(self._read(self._address(parent, offset)))
        except ValueError as error:
            raise Reject("invalid_handle") from error
        if target not in self.allocations:
            raise Reject("invalid_handle")
        return target

    def _resolve_identity(self, name: str) -> tuple[Handle, Handle, Allocation, ElementType]:
        identity = self.names.get(name)
        if identity is None or identity not in self.allocations:
            raise Reject("invalid_handle")
        allocation = self.allocations[identity]
        if allocation.kind != "identity":
            raise Reject("invalid_handle")
        backing = self._linked_handle(identity, 1)
        backing_allocation = self.allocations[backing]
        if backing_allocation.kind != "backing" or backing_allocation.element_type is None:
            raise Reject("type_mismatch")
        element_type, _ = self._decode_backing_tag(backing)
        if element_type != backing_allocation.element_type:
            raise Reject("type_mismatch")
        length = self._header_int(backing, 1)
        capacity = self._header_int(backing, 2)
        expected = BACKING_HEADER_WORDS + capacity * element_type.width_words
        if length < 0 or length > capacity or expected != backing_allocation.size:
            raise Reject("invalid_encoding")
        return identity, backing, backing_allocation, element_type

    def _identity_refs(self, handle: Handle) -> int:
        return self._header_int(handle, 0)

    def _backing_owners(self, handle: Handle) -> int:
        return self._header_int(handle, 0)

    def _slot(self, backing: Handle, element_type: ElementType, index: int) -> Any:
        start = self._address(backing, BACKING_HEADER_WORDS + index * element_type.width_words)
        if element_type.category == "string":
            raw = self._read(start)
            if raw == 0:
                return None
            try:
                handle = unpack_handle(raw)
            except ValueError as error:
                raise Reject("invalid_encoding") from error
            self._validate_string(handle)
            return handle
        words = tuple(self._read(start + offset)
                      for offset in range(element_type.width_words))
        try:
            return element_type.decode(words)
        except (ValueError, TypeError) as error:
            raise Reject("invalid_encoding") from error

    def _values(self, backing: Handle, element_type: ElementType,
                length: int | None = None) -> list[Any]:
        actual = self._header_int(backing, 1) if length is None else length
        return [self._slot(backing, element_type, index) for index in range(actual)]

    def _string_refcount(self, handle: Handle) -> int:
        return self._header_int(handle, 0)

    def _validate_string(self, handle: Handle) -> None:
        allocation = self.allocations.get(handle)
        if allocation is None or allocation.kind != "string":
            raise Reject("invalid_handle")
        if self._header_int(handle, 3) != STRING_OBJECT_TAG:
            raise Reject("invalid_encoding")
        try:
            self._string_text(handle)
        except (ValueError, TypeError) as error:
            raise Reject("invalid_encoding") from error

    def _string_text(self, handle: Handle) -> str:
        allocation = self.allocations.get(handle)
        if allocation is None or allocation.kind != "string":
            raise Reject("invalid_handle")
        unit_count = self._header_int(handle, 2)
        word_count = (unit_count + STRING_UNITS_PER_WORD - 1) // STRING_UNITS_PER_WORD
        if (unit_count <= 0 or self._header_int(handle, 1) <= 0 or
                allocation.size != STRING_HEADER_WORDS + word_count):
            raise ValueError("Managed string header does not match its extent.")
        payload = tuple(
            self._read(allocation.start + STRING_HEADER_WORDS + index)
            for index in range(word_count)
        )
        return _unpack_utf9t(payload, unit_count, self._header_int(handle, 1))

    def _edges(self, element_type: ElementType, values: Iterable[Any]) -> Counter[Handle]:
        if element_type.category != "string":
            return Counter()
        counts: Counter[Handle] = Counter()
        for value in values:
            element_type.validate(value)
            if value is not None:
                self._validate_string(value)
                counts[value] += 1
        return counts

    def _check_edge_delta(self, increments: Counter[Handle],
                          decrements: Counter[Handle] = Counter()) -> None:
        for handle, count in increments.items():
            if self._string_refcount(handle) + count > WORD_MAX:
                self._fail("reference_count_overflow")
        for handle, count in decrements.items():
            if self._string_refcount(handle) < count:
                self._fail("invalid_encoding")

    def _adjust_edges(self, increments: Counter[Handle],
                      decrements: Counter[Handle] = Counter()) -> None:
        for handle in set(increments) | set(decrements):
            delta = increments[handle] - decrements[handle]
            if not delta:
                continue
            address = self._address(handle, 0)
            self._write(address, self._string_refcount(handle) + delta)
            self.metrics.reference_adjustments += abs(delta)
        self._reclaim_zero_strings(set(increments) | set(decrements))

    def _reclaim_zero_strings(self, handles: set[Handle]) -> None:
        for handle in tuple(handles):
            if handle in self.allocations and self._string_refcount(handle) == 0:
                if handle in self.root_strings:
                    raise AssertionError("A rooted string reached zero references.")
                self._release_allocation(handle)

    def new_string(self, text: str) -> Handle | None:
        if type(text) is not str:
            raise ValueError("String text must be str.")
        units = _utf9t_units(text)
        if not text:
            return None
        payload = _pack_utf9t(text)
        size = STRING_HEADER_WORDS + len(payload)
        starts = self._extent_plan((size,))
        handles = self._allocate_handle_plan(1)
        start = starts[0]
        writes: dict[int, Any] = {
            start: 1, start + 1: len(text), start + 2: len(units),
            start + 3: STRING_OBJECT_TAG,
        }
        writes.update({start + STRING_HEADER_WORDS + index: word
                       for index, word in enumerate(payload) if word != 0})
        self._preflight_frames(writes)
        self._commit_allocations(starts, (size,), handles, ("string",), (None,))
        for address, value in writes.items():
            self._write(address, value)
        self.root_strings.add(handles[0])
        return handles[0]

    def release_string_root(self, handle: Handle) -> None:
        self._validate_string(handle)
        if handle not in self.root_strings:
            raise Reject("invalid_handle")
        if self._string_refcount(handle) <= 0:
            raise Reject("invalid_encoding")
        self.root_strings.remove(handle)
        remaining = self._string_refcount(handle) - 1
        self.metrics.reference_adjustments += 1
        if remaining:
            self._write(self._address(handle, 0), remaining)
        else:
            self._release_allocation(handle)

    def _release_allocation(self, handle: Handle) -> None:
        allocation = self.allocations.pop(handle)
        for address in range(allocation.start, allocation.start + allocation.size):
            self.cells.pop(address, None)
        for page in self._allocation_pages(allocation.start, allocation.size):
            self.page_owners[page] -= 1
            if self.page_owners[page] == 0:
                del self.page_owners[page]
                self.resident_pages.discard(page)
        self._insert_free_extent(allocation.start, allocation.size)
        self.free_ids.add(handle.identifier)
        self.generations[handle.identifier] += 1
        self.metrics.reclaimed_words += allocation.size

    def _insert_free_extent(self, start: int, size: int) -> None:
        ranges = sorted((*self.free_extents, (start, size)))
        merged: list[tuple[int, int]] = []
        for item_start, item_size in ranges:
            if merged and merged[-1][0] + merged[-1][1] == item_start:
                prior_start, prior_size = merged[-1]
                merged[-1] = (prior_start, prior_size + item_size)
            else:
                merged.append((item_start, item_size))
        self.free_extents = merged

    def _fresh_array(self, name: str, element_type: ElementType, values: list[Any],
                     capacity: int, fixed: bool, *, edge_mode: str = "retain",
                     identity_handle: Handle | None = None,
                     backing_handle: Handle | None = None,
                     starts: tuple[int, ...] | None = None) -> tuple[Handle, Handle]:
        if name in self.names:
            raise Reject("name_exists")
        if type(capacity) is not int or type(fixed) is not bool:
            self._fail("invalid_allocation_size")
        if capacity < len(values) or capacity < 0:
            raise Reject("invalid_allocation_size")
        for value in values:
            element_type.validate(value)
        backing_size = BACKING_HEADER_WORDS + capacity * element_type.width_words
        if starts is None:
            starts = self._extent_plan((backing_size, IDENTITY_WORDS))
        if identity_handle is None or backing_handle is None:
            planned = self._allocate_handle_plan(2)
            backing_handle, identity_handle = planned
        edge_counts = self._edges(element_type, values)
        if edge_mode == "retain":
            self._check_edge_delta(edge_counts)
        elif edge_mode != "transfer":
            raise ValueError("Unknown string-edge mode.")
        backing_start, identity_start = starts
        writes: dict[int, Any] = {
            backing_start: 1,
            backing_start + 1: len(values),
            backing_start + 2: capacity,
            backing_start + 3: self._tag_word(element_type, fixed),
            identity_start: 1,
            identity_start + 1: pack_handle(backing_handle),
        }
        for index, value in enumerate(values):
            encoded = element_type.encode(value)
            for word_index, word in enumerate(encoded):
                if word is None or word == 0:
                    continue
                writes[backing_start + BACKING_HEADER_WORDS +
                       index * element_type.width_words + word_index] = word
        self._preflight_frames(self._needed_write_addresses(writes))
        self._commit_allocations(
            starts, (backing_size, IDENTITY_WORDS),
            (backing_handle, identity_handle), ("backing", "identity"),
            (element_type, element_type),
        )
        for address, value in writes.items():
            self._write(address, value)
        if edge_mode == "retain":
            self._adjust_edges(edge_counts)
        self.names[name] = identity_handle
        return identity_handle, backing_handle

    def create_array(self, name: str, element_type: ElementType,
                     values: Iterable[Any], capacity: int | None = None,
                     fixed: bool = False) -> Handle:
        copied = list(values)
        actual_capacity = len(copied) if capacity is None else capacity
        identity, _ = self._fresh_array(name, element_type, copied, actual_capacity, fixed)
        self.metrics.successful_operations += 1
        self.check_invariants()
        return identity

    def _new_name(self, name: str) -> None:
        if name in self.names:
            raise Reject("name_exists")

    def alias(self, destination: str, source: str) -> None:
        self._new_name(destination)
        identity, _, _, _ = self._resolve_identity(source)
        count = self._identity_refs(identity)
        if count >= WORD_MAX:
            self._fail("reference_count_overflow")
        self._write(self._address(identity, 0), count + 1)
        self.metrics.reference_adjustments += 1
        self.names[destination] = identity
        self.metrics.successful_operations += 1
        self.check_invariants()

    def snapshot(self, destination: str, source: str) -> Handle:
        self._new_name(destination)
        _, backing, _, _ = self._resolve_identity(source)
        owners = self._backing_owners(backing)
        if owners >= WORD_MAX:
            self._fail("reference_count_overflow")
        starts = self._extent_plan((IDENTITY_WORDS,))
        identity = self._allocate_handle_plan(1)[0]
        writes = {starts[0]: 1, starts[0] + 1: pack_handle(backing)}
        self._preflight_frames(writes)
        self._commit_allocations(starts, (IDENTITY_WORDS,), (identity,),
                                 ("identity",), (None,))
        for address, value in writes.items():
            self._write(address, value)
        self._write(self._address(backing, 0), owners + 1)
        self.metrics.reference_adjustments += 1
        self.names[destination] = identity
        self.metrics.successful_operations += 1
        self.check_invariants()
        return identity

    def array_identity(self, name: str) -> Handle:
        return self._resolve_identity(name)[0]

    def backing_handle(self, name: str) -> Handle:
        return self._resolve_identity(name)[1]

    def length_capacity(self, name: str) -> tuple[int, int]:
        _, backing, _, _ = self._resolve_identity(name)
        return self._header_int(backing, 1), self._header_int(backing, 2)

    def identity_refcount(self, name: str) -> int:
        return self._identity_refs(self._resolve_identity(name)[0])

    def backing_owner_count(self, name: str) -> int:
        return self._backing_owners(self._resolve_identity(name)[1])

    def read(self, name: str, index: int) -> Any:
        _, backing, _, element_type = self._resolve_identity(name)
        length = self._header_int(backing, 1)
        if type(index) is not int or index < 0 or index >= length:
            self._fail("bounds")
        result = self._slot(backing, element_type, index)
        self.metrics.successful_operations += 1
        return result

    def _commit_replacement(self, identity: Handle, old_backing: Handle,
                            element_type: ElementType, values: list[Any], capacity: int,
                            fixed: bool) -> Handle:
        if self._backing_owners(old_backing) <= 1:
            raise AssertionError("COW replacement requires shared backing.")
        old_capacity = self._header_int(old_backing, 2)
        new_size = BACKING_HEADER_WORDS + capacity * element_type.width_words
        starts = self._extent_plan((new_size,))
        backing_handle = self._allocate_handle_plan(1)[0]
        start = starts[0]
        writes: dict[int, Any] = {
            start: 1, start + 1: len(values), start + 2: capacity,
            start + 3: self._tag_word(element_type, fixed),
        }
        for index, value in enumerate(values):
            for wi, word in enumerate(element_type.encode(value)):
                if word is not None and word != 0:
                    writes[start + BACKING_HEADER_WORDS +
                           index * element_type.width_words + wi] = word
        edges = self._edges(element_type, values)
        self._check_edge_delta(edges)
        self._preflight_frames(self._needed_write_addresses(writes))
        self._commit_allocations(starts, (new_size,), (backing_handle,),
                                 ("backing",), (element_type,))
        for address, value in writes.items():
            self._write(address, value)
        self._adjust_edges(edges)
        old_owners = self._backing_owners(old_backing)
        self._write(self._address(old_backing, 0), old_owners - 1)
        self.metrics.reference_adjustments += 1
        self._write(self._address(identity, 1), pack_handle(backing_handle))
        self.metrics.cow_detachments += 1
        self.metrics.logical_payload_words_copied += len(values) * element_type.width_words
        self.metrics.nonzero_architectural_words_copied += sum(
            1 for value in values for word in element_type.encode(value)
            if word is not None and word != 0)
        self.metrics.physical_growth_operations += int(capacity != old_capacity)
        return backing_handle

    def write(self, name: str, index: int, value: Any) -> None:
        identity, backing, allocation, element_type = self._resolve_identity(name)
        element_type.validate(value)
        length = self._header_int(backing, 1)
        if type(index) is not int or index < 0 or index >= length:
            self._fail("bounds")
        values = self._values(backing, element_type)
        old_value = values[index]
        values[index] = value
        old_edges = self._edges(element_type, [old_value])
        new_edges = self._edges(element_type, [value])
        if element_type.category == "string" and old_value == value:
            self.metrics.successful_operations += 1
            return
        if self._backing_owners(backing) > 1:
            self._commit_replacement(identity, backing, element_type, values,
                                     self._header_int(backing, 2),
                                     self._is_fixed(backing, element_type))
        else:
            self._check_edge_delta(new_edges, old_edges)
            start = self._address(backing, BACKING_HEADER_WORDS +
                                  index * element_type.width_words)
            encoded = element_type.encode(value)
            addresses = [start + offset for offset in range(len(encoded))]
            if element_type.category == "string" and value is None:
                addresses = []
            self._preflight_frames(addresses)
            self._adjust_edges(new_edges, old_edges)
            for offset, word in enumerate(encoded):
                self._write(start + offset, word, explicit_zero=element_type.category != "string")
            self.metrics.inplace_mutations += 1
        self.metrics.successful_operations += 1
        self.check_invariants()

    def _growth_candidates(self, capacity: int, required: int, policy: int,
                           maximum: int) -> list[int]:
        if type(policy) is not int or policy not in (-1, 0, 1, 2, 3):
            self._fail("invalid_policy")
        if required <= capacity:
            return [capacity]
        if capacity == 0:
            return [required]
        if policy == 0:
            return []
        factors = (3, 2, 1) if policy == -1 else (policy,)
        candidates: list[int] = []
        for factor in factors:
            geometric = ((3 * capacity + 1) // 2 if factor == 1
                         else factor * capacity)
            candidate = min(maximum, max(required, geometric))
            if candidate > capacity and candidate not in candidates:
                candidates.append(candidate)
        return candidates

    def push_many(self, destination: str, incoming_name: str, policy: int = -1) -> None:
        identity, backing, allocation, element_type = self._resolve_identity(destination)
        _, source_backing, _, source_type = self._resolve_identity(incoming_name)
        if source_type != element_type:
            self._fail("type_mismatch")
        if type(policy) is not int or policy not in (-1, 0, 1, 2, 3):
            self._fail("invalid_policy")
        old_length = self._header_int(backing, 1)
        old_capacity = self._header_int(backing, 2)
        incoming_length = self._header_int(source_backing, 1)
        if incoming_length == 0:
            self.metrics.successful_operations += 1
            return
        values = self._values(backing, element_type, old_length)
        incoming_values = self._values(source_backing, element_type, incoming_length)
        required = old_length + incoming_length
        maximum = max(0, (self.logical_words - BACKING_HEADER_WORDS - IDENTITY_WORDS) //
                      element_type.width_words)
        if required > maximum:
            self._fail("logical_exhaustion")
        fixed = self._is_fixed(backing, element_type)
        if required > old_capacity and (fixed or policy == 0):
            self._fail("bounds")
        candidate_list = self._growth_candidates(old_capacity, required, policy, maximum)
        if not candidate_list:
            self._fail("bounds")
        combined = values + incoming_values
        incoming_edges = self._edges(element_type, incoming_values)
        if element_type.category == "string":
            self._check_edge_delta(incoming_edges)
        if self._backing_owners(backing) == 1 and required <= old_capacity:
            if element_type.category == "string":
                self._check_edge_delta(incoming_edges)
            start = self._address(backing, BACKING_HEADER_WORDS +
                                  old_length * element_type.width_words)
            write_addresses = []
            for index, value in enumerate(incoming_values):
                encoded = element_type.encode(value)
                for word_index, word in enumerate(encoded):
                    if (word is not None and
                            (word != 0 or element_type.category != "string")):
                        write_addresses.append(start + index * element_type.width_words + word_index)
            write_addresses.append(self._address(backing, 1))
            self._preflight_frames(write_addresses)
            self._adjust_edges(incoming_edges)
            for index, value in enumerate(incoming_values):
                encoded = element_type.encode(value)
                slot = start + index * element_type.width_words
                for word_index, word in enumerate(encoded):
                    self._write(slot + word_index, word,
                                explicit_zero=element_type.category != "string")
            self._write(self._address(backing, 1), required)
            self.metrics.inplace_mutations += 1
            self.metrics.successful_operations += 1
            self.check_invariants()
            return

        failures = 0
        last_failure: str | None = None
        shared = self._backing_owners(backing) > 1
        for capacity in candidate_list:
            try:
                if shared:
                    new_size = BACKING_HEADER_WORDS + capacity * element_type.width_words
                    starts = self._extent_plan((new_size,))
                    new_handle = self._allocate_handle_plan(1)[0]
                    start = starts[0]
                    writes = {
                        start: 1, start + 1: required, start + 2: capacity,
                        start + 3: self._tag_word(element_type, fixed),
                    }
                    for index, value in enumerate(combined):
                        for wi, word in enumerate(element_type.encode(value)):
                            if word is not None and word != 0:
                                writes[start + BACKING_HEADER_WORDS +
                                       index * element_type.width_words + wi] = word
                    edges = self._edges(element_type, combined)
                    self._check_edge_delta(edges)
                    self._preflight_frames(self._needed_write_addresses(writes))
                    self._commit_allocations(starts, (new_size,), (new_handle,),
                                             ("backing",), (element_type,))
                    for address, word in writes.items():
                        self._write(address, word)
                    self._adjust_edges(edges)
                    self._write(self._address(backing, 0), self._backing_owners(backing) - 1)
                    self.metrics.reference_adjustments += 1
                    self._write(self._address(identity, 1), pack_handle(new_handle))
                    self.metrics.cow_detachments += 1
                    self.metrics.logical_payload_words_copied += (
                        old_length * element_type.width_words)
                    self.metrics.nonzero_architectural_words_copied += sum(
                        1 for value in values for word in element_type.encode(value)
                        if word is not None and word != 0)
                    if capacity != old_capacity:
                        self.metrics.physical_growth_operations += 1
                else:
                    old_allocation = self.allocations[backing]
                    new_size = BACKING_HEADER_WORDS + capacity * element_type.width_words
                    starts = self._extent_plan((new_size,))
                    start = starts[0]
                    stage_writes = {
                        start: 1, start + 1: old_length, start + 2: capacity,
                        start + 3: self._tag_word(element_type, fixed),
                    }
                    for index, value in enumerate(values):
                        for wi, word in enumerate(element_type.encode(value)):
                            if word is not None and word != 0:
                                stage_writes[start + BACKING_HEADER_WORDS +
                                             index * element_type.width_words + wi] = word
                    stage_cold = self._preflight_frames(
                        self._needed_write_addresses(stage_writes))
                    old_pages = self._allocation_pages(old_allocation.start, old_allocation.size)
                    new_pages = self._allocation_pages(start, new_size)
                    projected_owners = Counter(self.page_owners)
                    for page in new_pages:
                        projected_owners[page] += 1
                    for page in old_pages:
                        projected_owners[page] -= 1
                    reclaimed = {page for page in old_pages if projected_owners[page] == 0}
                    projected_resident = (self.resident_pages | stage_cold) - reclaimed
                    append_pages = {
                        (start + BACKING_HEADER_WORDS +
                         (old_length + index) * element_type.width_words + wi) //
                        self.page_words
                        for index, value in enumerate(incoming_values)
                        for wi, word in enumerate(element_type.encode(value))
                        if word is not None and word != 0
                    }
                    append_cold = append_pages - projected_resident
                    available_after_stage = self.physical_frames - len(projected_resident)
                    if len(append_cold) > available_after_stage:
                        self._fail("physical_frame_exhaustion")
                    self._take_extent(start, new_size)
                    self.metrics.peak_live_words = max(
                        self.metrics.peak_live_words, self.live_words + new_size)
                    for page in new_pages:
                        self.page_owners[page] += 1
                    self.metrics.allocated_words += new_size
                    self.allocations[backing] = Allocation(
                        backing, start, new_size, "backing", element_type)
                    for address, word in stage_writes.items():
                        self._write(address, word)
                    for address in range(old_allocation.start,
                                         old_allocation.start + old_allocation.size):
                        self.cells.pop(address, None)
                    for page in old_pages:
                        self.page_owners[page] -= 1
                        if self.page_owners[page] == 0:
                            del self.page_owners[page]
                            self.resident_pages.discard(page)
                    self._insert_free_extent(old_allocation.start, old_allocation.size)
                    self.metrics.reclaimed_words += old_allocation.size
                    for address in range(start + BACKING_HEADER_WORDS +
                                         old_length * element_type.width_words,
                                         start + BACKING_HEADER_WORDS +
                                         required * element_type.width_words):
                        word = next(
                            (encoded for index, value in enumerate(incoming_values)
                             for wi, encoded in enumerate(element_type.encode(value))
                             if address == start + BACKING_HEADER_WORDS +
                             (old_length + index) * element_type.width_words + wi),
                            0,
                        )
                        self._write(address, word)
                    if element_type.category == "string":
                        self._adjust_edges(incoming_edges)
                    self._write(start + 1, required)
                    self.metrics.logical_payload_words_copied += (
                        old_length * element_type.width_words)
                    self.metrics.nonzero_architectural_words_copied += sum(
                        1 for value in values for word in element_type.encode(value)
                        if word is not None and word != 0)
                    if capacity != old_capacity:
                        self.metrics.physical_growth_operations += 1
                self.metrics.successful_operations += 1
                if failures:
                    self.metrics.logical_growth_fallbacks += failures
                self.check_invariants()
                return
            except Reject as error:
                if error.reason not in ("logical_exhaustion", "fragmentation",
                                        "physical_frame_exhaustion",
                                        "identifier_exhaustion"):
                    raise
                last_failure = error.reason
                self.metrics.rejected_operations -= 1
                failures += 1
                if error.reason == "fragmentation":
                    self.metrics.fragmentation_failures += 1
                elif error.reason == "physical_frame_exhaustion":
                    self.metrics.frame_failures += 1
                elif error.reason == "identifier_exhaustion":
                    self.metrics.identifier_failures += 1
                continue
        self._fail(last_failure or "memory_limit_exceeded")

    def pop_many(self, source: str, destination: str, count: int) -> None:
        self._new_name(destination)
        identity, backing, _, element_type = self._resolve_identity(source)
        length = self._header_int(backing, 1)
        capacity = self._header_int(backing, 2)
        if type(count) is not int or count < 0 or count > length:
            self._fail("bounds")
        values = self._values(backing, element_type)
        split = length - count
        prefix, suffix = values[:split], values[split:]
        shared = self._backing_owners(backing) > 1
        if count == 0:
            self._fresh_array(destination, element_type, [], 0, False)
            self.metrics.successful_operations += 1
            self.check_invariants()
            return
        if shared:
            old_owner_count = self._backing_owners(backing)
            new_prefix_size = BACKING_HEADER_WORDS + capacity * element_type.width_words
            suffix_size = BACKING_HEADER_WORDS + count * element_type.width_words
            starts = self._extent_plan((new_prefix_size, suffix_size, IDENTITY_WORDS))
            backing_new, suffix_backing, suffix_identity = self._allocate_handle_plan(3)
            prefix_edges = self._edges(element_type, prefix)
            suffix_edges = self._edges(element_type, suffix)
            self._check_edge_delta(prefix_edges + suffix_edges)
            writes: dict[int, Any] = {}
            for start, items, cap, target, fixed in (
                    (starts[0], prefix, capacity, backing_new,
                     self._is_fixed(backing, element_type)),
                    (starts[1], suffix, count, suffix_backing, False)):
                writes.update({
                    start: 1, start + 1: len(items), start + 2: cap,
                    start + 3: (-element_type.tag if fixed else element_type.tag)
                    if element_type.tag is not None else self._tag_word(element_type, fixed),
                })
                for index, value in enumerate(items):
                    for wi, word in enumerate(element_type.encode(value)):
                        if word is not None and word != 0:
                            writes[start + BACKING_HEADER_WORDS +
                                   index * element_type.width_words + wi] = word
            writes[starts[2]] = 1
            writes[starts[2] + 1] = pack_handle(suffix_backing)
            self._preflight_frames(self._needed_write_addresses(writes))
            self._commit_allocations(
                starts, (new_prefix_size, suffix_size, IDENTITY_WORDS),
                (backing_new, suffix_backing, suffix_identity),
                ("backing", "backing", "identity"),
                (element_type, element_type, None),
            )
            for address, word in writes.items():
                self._write(address, word)
            self._adjust_edges(prefix_edges + suffix_edges)
            self._write(self._address(identity, 1), pack_handle(backing_new))
            self._write(self._address(backing, 0), old_owner_count - 1)
            self.metrics.reference_adjustments += 1
            self.names[destination] = suffix_identity
            self.metrics.cow_detachments += 1
            self.metrics.logical_payload_words_copied += length * element_type.width_words
            self.metrics.nonzero_architectural_words_copied += sum(
                1 for value in values for word in element_type.encode(value)
                if word is not None and word != 0)
        else:
            starts = self._extent_plan((BACKING_HEADER_WORDS +
                                        count * element_type.width_words,
                                        IDENTITY_WORDS))
            suffix_backing, suffix_identity = self._allocate_handle_plan(2)
            suffix_edges = self._edges(element_type, suffix)
            writes = {
                starts[0]: 1, starts[0] + 1: count, starts[0] + 2: count,
                starts[0] + 3: self._tag_word(element_type, False),
                starts[1]: 1, starts[1] + 1: pack_handle(suffix_backing),
            }
            for index, value in enumerate(suffix):
                for wi, word in enumerate(element_type.encode(value)):
                    if word is not None and word != 0:
                        writes[starts[0] + BACKING_HEADER_WORDS +
                               index * element_type.width_words + wi] = word
            self._preflight_frames(self._needed_write_addresses(writes))
            self._commit_allocations(
                starts, (BACKING_HEADER_WORDS + count * element_type.width_words,
                         IDENTITY_WORDS),
                (suffix_backing, suffix_identity), ("backing", "identity"),
                (element_type, None),
            )
            for address, word in writes.items():
                self._write(address, word)
            # The outgoing string-cell edges move to the suffix, with no
            # reference-count adjustment when the source is exclusive.
            if element_type.category != "string":
                pass
            for index in range(split, length):
                start = self._address(backing, BACKING_HEADER_WORDS +
                                      index * element_type.width_words)
                for wi in range(element_type.width_words):
                    self._write(start + wi, 0)
            self._write(self._address(backing, 1), split)
            self.names[destination] = suffix_identity
            self.metrics.logical_payload_words_copied += count * element_type.width_words
            self.metrics.nonzero_architectural_words_copied += sum(
                1 for value in suffix for word in element_type.encode(value)
                if word is not None and word != 0)
        self.metrics.successful_operations += 1
        self.check_invariants()

    def slice(self, source: str, destination: str, start: int, count: int) -> None:
        self._new_name(destination)
        _, backing, _, element_type = self._resolve_identity(source)
        length = self._header_int(backing, 1)
        if (type(start) is not int or type(count) is not int or
                not -WORD_MAX <= start <= WORD_MAX or
                not -WORD_MAX <= count <= WORD_MAX or start < 0 or count < 0 or
                start > length or count > length - start):
            self._fail("invalid_range")
        values = self._values(backing, element_type)[start:start + count]
        self._fresh_array(destination, element_type, values, count, False)
        self.metrics.logical_payload_words_copied += count * element_type.width_words
        self.metrics.nonzero_architectural_words_copied += sum(
            1 for value in values for word in element_type.encode(value)
            if word is not None and word != 0)
        self.metrics.successful_operations += 1
        self.check_invariants()

    def concat(self, left: str, right: str, destination: str) -> None:
        self._new_name(destination)
        _, left_backing, _, left_type = self._resolve_identity(left)
        _, right_backing, _, right_type = self._resolve_identity(right)
        if left_type != right_type:
            self._fail("type_mismatch")
        left_values = self._values(left_backing, left_type)
        right_values = self._values(right_backing, right_type)
        total = len(left_values) + len(right_values)
        maximum = max(0, (self.logical_words - BACKING_HEADER_WORDS - IDENTITY_WORDS) //
                      left_type.width_words)
        if total > maximum:
            self._fail("arithmetic_overflow")
        values = left_values + right_values
        self._fresh_array(destination, left_type, values, total, False)
        self.metrics.logical_payload_words_copied += total * left_type.width_words
        self.metrics.nonzero_architectural_words_copied += sum(
            1 for value in values for word in left_type.encode(value)
            if word is not None and word != 0)
        self.metrics.successful_operations += 1
        self.check_invariants()

    def copy(self, source: str, destination: str, *, deep: bool = False) -> None:
        self._new_name(destination)
        _, backing, _, element_type = self._resolve_identity(source)
        values = self._values(backing, element_type)
        capacity = self._header_int(backing, 2)
        fixed = self._is_fixed(backing, element_type)
        if element_type.category != "string" or not deep:
            self._fresh_array(destination, element_type, values, capacity, fixed)
        else:
            source_counts = self._edges(element_type, values)
            unique_children = list(source_counts)
            clone_payloads = [
                (self._string_text(handle), source_counts[handle])
                for handle in unique_children
            ]
            remapped_handles: dict[Handle, Handle] = {}
            sizes = [
                STRING_HEADER_WORDS + len(_pack_utf9t(text))
                for text, _ in clone_payloads
            ]
            sizes.extend((BACKING_HEADER_WORDS + capacity, IDENTITY_WORDS))
            starts = self._extent_plan(sizes)
            handles = self._allocate_handle_plan(len(sizes))
            clone_count = len(unique_children)
            for index, handle in enumerate(unique_children):
                remapped_handles[handle] = handles[index]
            remapped: list[Any] = []
            for value in values:
                remapped.append(None if value is None else remapped_handles[value])
            backing_handle, identity_handle = handles[clone_count:clone_count + 2]
            backing_start, identity_start = starts[clone_count:clone_count + 2]
            writes: dict[int, Any] = {}
            for index, (text, refs) in enumerate(clone_payloads):
                start = starts[index]
                payload = _pack_utf9t(text)
                writes.update({
                    start: refs, start + 1: len(text),
                    start + 2: len(_utf9t_units(text)),
                    start + 3: STRING_OBJECT_TAG,
                })
                writes.update({
                    start + STRING_HEADER_WORDS + offset: word
                    for offset, word in enumerate(payload) if word != 0
                })
            writes.update({
                backing_start: 1, backing_start + 1: len(remapped),
                backing_start + 2: capacity,
                backing_start + 3: self._tag_word(element_type, fixed),
                identity_start: 1, identity_start + 1: pack_handle(backing_handle),
            })
            for index, value in enumerate(remapped):
                if value is not None:
                    writes[backing_start + BACKING_HEADER_WORDS + index] = (
                        pack_handle(value) if value is not None else 0
                    )
            self._preflight_frames(self._needed_write_addresses(writes))
            all_kinds = ("string",) * clone_count + ("backing", "identity")
            all_types = (None,) * clone_count + (element_type, element_type)
            self._commit_allocations(starts, tuple(sizes), handles, all_kinds,
                                     all_types)
            for address, word in writes.items():
                self._write(address, word)
            self.names[destination] = identity_handle
        self.metrics.logical_payload_words_copied += len(values) * element_type.width_words
        self.metrics.nonzero_architectural_words_copied += sum(
            1 for value in values for word in element_type.encode(value)
            if word is not None and word != 0)
        self.metrics.successful_operations += 1
        self.check_invariants()

    def release(self, name: str) -> None:
        identity = self.names.get(name)
        if identity is None:
            self._fail("invalid_handle")
        count = self._identity_refs(identity)
        backing = self._linked_handle(identity, 1)
        backing_owners = self._backing_owners(backing)
        element_type = self.allocations[backing].element_type
        assert element_type is not None
        final_backing_owner = backing_owners == 1
        edge_counts = self._edges(
            element_type, self._values(backing, element_type)
        ) if final_backing_owner else Counter()
        self._check_edge_delta(Counter(), edge_counts)
        del self.names[name]
        self.metrics.reference_adjustments += 1
        if count > 1:
            self._write(self._address(identity, 0), count - 1)
        else:
            self._release_allocation(identity)
            self._write(self._address(backing, 0), backing_owners - 1)
            if final_backing_owner:
                self._adjust_edges(Counter(), edge_counts)
                self._release_allocation(backing)
            else:
                self.metrics.reference_adjustments += 1
        self.metrics.successful_operations += 1
        self.check_invariants()

    def external_extent(self, name: str, size: int) -> Handle:
        """Test-only allocator obstruction; not a guest array operation."""
        if name in self.names:
            raise Reject("name_exists")
        starts = self._extent_plan((size,))
        handle = self._allocate_handle_plan(1)[0]
        self._commit_allocations(starts, (size,), (handle,), ("external",), (None,))
        return handle

    def release_external(self, handle: Handle) -> None:
        allocation = self.allocations.get(handle)
        if allocation is None or allocation.kind != "external":
            raise Reject("invalid_handle")
        self._release_allocation(handle)
        self.check_invariants()

    def semantic_visible(self) -> dict[str, list[Any]]:
        output = {}
        for name in sorted(self.names):
            _, backing, _, element_type = self._resolve_identity(name)
            values = self._values(backing, element_type)
            if element_type.category == "string":
                output[name] = [
                    "" if value is None else self._string_text(value)
                    for value in values
                ]
            elif element_type.category == "float":
                output[name] = values
            else:
                output[name] = values
        return output

    def identity_groups(self) -> list[list[str]]:
        groups: dict[Handle, list[str]] = {}
        for name, identity in self.names.items():
            groups.setdefault(identity, []).append(name)
        return sorted((sorted(names) for names in groups.values()), key=lambda x: x[0])

    def backing_groups(self) -> list[list[str]]:
        groups: dict[Handle, list[str]] = {}
        for name in self.names:
            groups.setdefault(self.backing_handle(name), []).append(name)
        return sorted((sorted(names) for names in groups.values()), key=lambda x: x[0])

    def _fail(self, reason: str) -> None:
        self.metrics.rejected_operations += 1
        if reason in ("logical_exhaustion", "fragmentation",
                      "physical_frame_exhaustion", "identifier_exhaustion",
                      "memory_limit_exceeded"):
            self.metrics.allocation_failures += 1
            if reason == "fragmentation":
                self.metrics.fragmentation_failures += 1
            elif reason == "physical_frame_exhaustion":
                self.metrics.frame_failures += 1
            elif reason == "identifier_exhaustion":
                self.metrics.identifier_failures += 1
        raise Reject(reason)

    def fingerprint(self) -> tuple[Any, ...]:
        return (
            tuple(sorted((handle, allocation.start, allocation.size, allocation.kind,
                          allocation.element_type)
                         for handle, allocation in self.allocations.items())),
            tuple(sorted(self.cells.items(), key=lambda item: item[0])),
            tuple(sorted(self.free_extents)),
            tuple(sorted(self.free_ids)),
            tuple(self.generations),
            tuple(sorted(self.page_owners.items())),
            tuple(sorted(self.resident_pages)),
            tuple(sorted(self.names.items())),
            tuple(sorted(self.root_strings)),
        )

    def check_invariants(self) -> None:
        ranges = [(allocation.start, allocation.start + allocation.size, handle)
                  for handle, allocation in self.allocations.items()]
        ranges.sort()
        cursor = 0
        for start, end, _ in ranges:
            if start < cursor or end < start or end > self.logical_words:
                raise AssertionError("Allocation overlap or range error.")
            cursor = end
        partition = sorted([(start, start + size) for start, size in self.free_extents] +
                           [(start, end) for start, end, _ in ranges])
        cursor = 0
        for start, end in partition:
            if start != cursor or end < start:
                raise AssertionError("Logical free/live partition is not exact.")
            cursor = end
        if cursor != self.logical_words:
            raise AssertionError("Logical partition does not cover the arena.")
        expected_pages: Counter[int] = Counter()
        for allocation in self.allocations.values():
            for page in self._allocation_pages(allocation.start, allocation.size):
                expected_pages[page] += 1
        if expected_pages != self.page_owners:
            raise AssertionError("Page owner counts disagree with live extents.")
        if not self.resident_pages <= set(self.page_owners):
            raise AssertionError("A resident frame has no logical owner.")
        if len(self.resident_pages) > self.physical_frames:
            raise AssertionError("Physical frame limit exceeded.")
        for address in self.cells:
            if address // self.page_words not in self.resident_pages:
                raise AssertionError("A stored word is on a nonresident page.")
            if not any(start <= address < end for start, end, _ in ranges):
                raise AssertionError("Stored word is outside live allocations.")
            if isinstance(self.cells[address], Handle):
                raise AssertionError("Host handle object stored as a protected word.")

        identity_groups: Counter[Handle] = Counter(self.names.values())
        backing_groups: Counter[Handle] = Counter()
        string_edges: Counter[Handle] = Counter(self.root_strings)
        for handle, allocation in self.allocations.items():
            if allocation.kind == "identity":
                if self._identity_refs(handle) != identity_groups[handle]:
                    raise AssertionError("Identity refcount disagrees with name roots.")
                try:
                    backing = self._linked_handle(handle, 1)
                except Reject as error:
                    raise AssertionError("Identity links to a stale backing.") from error
                backing_groups[backing] += 1
            elif allocation.kind == "backing":
                element_type = allocation.element_type
                assert element_type is not None
                try:
                    tagged_type, _ = self._decode_backing_tag(handle)
                except Reject as error:
                    raise AssertionError("Backing tag is invalid.") from error
                if tagged_type != element_type:
                    raise AssertionError("Backing side metadata disagrees with tag.")
                # Count all identity links before checking backing owners.
                # A relocated/detached backing can follow an existing identity
                # but precede a later snapshot in allocation iteration order.
                length = self._header_int(handle, 1)
                capacity = self._header_int(handle, 2)
                if not 0 <= length <= capacity:
                    raise AssertionError("Backing length/capacity invalid.")
                if allocation.size != BACKING_HEADER_WORDS + capacity * element_type.width_words:
                    raise AssertionError("Backing extent does not match element width.")
                for index in range(length, capacity):
                    start = allocation.start + BACKING_HEADER_WORDS + index * element_type.width_words
                    if any(self._read(start + wi) != 0 for wi in range(element_type.width_words)):
                        raise AssertionError("Inactive capacity cell is not zero.")
                values = self._values(handle, element_type, length)
                string_edges.update(self._edges(element_type, values))
            elif allocation.kind == "string":
                if self._header_int(handle, 3) != STRING_OBJECT_TAG:
                    raise AssertionError("String marker mismatch.")
                if self._header_int(handle, 0) <= 0:
                    raise AssertionError("Live string has nonpositive references.")
        for handle, allocation in self.allocations.items():
            if allocation.kind == "backing":
                if self._backing_owners(handle) != backing_groups[handle]:
                    raise AssertionError("Backing owner count disagrees with identity links.")
            if allocation.kind == "string":
                if self._string_refcount(handle) != string_edges[handle]:
                    raise AssertionError("String count disagrees with roots and cell edges.")


class EagerSemantics:
    """Small value-level oracle, independent of heap layout and reference counts."""

    def __init__(self) -> None:
        self.arrays: dict[str, tuple[ElementType, list[Any]]] = {}

    def create(self, name: str, element_type: ElementType, values: Iterable[Any]) -> None:
        self.arrays[name] = (element_type, list(values))

    def alias(self, destination: str, source: str) -> None:
        self.arrays[destination] = self.arrays[source]

    def snapshot(self, destination: str, source: str) -> None:
        element_type, values = self.arrays[source]
        self.arrays[destination] = (element_type, list(values))

    def copy(self, source: str, destination: str) -> None:
        self.snapshot(destination, source)

    def write(self, name: str, index: int, value: Any) -> None:
        self.arrays[name][1][index] = value

    def push_many(self, destination: str, source: str) -> None:
        self.arrays[destination][1].extend(list(self.arrays[source][1]))

    def pop_many(self, source: str, destination: str, count: int) -> None:
        values = self.arrays[source][1]
        suffix = list(values[len(values) - count:]) if count else []
        if count:
            del values[len(values) - count:]
        self.arrays[destination] = (self.arrays[source][0], suffix)

    def slice(self, source: str, destination: str, start: int, count: int) -> None:
        element_type, values = self.arrays[source]
        self.arrays[destination] = (element_type, list(values[start:start + count]))

    def concat(self, left: str, right: str, destination: str) -> None:
        element_type, a = self.arrays[left]
        _, b = self.arrays[right]
        self.arrays[destination] = (element_type, list(a) + list(b))

    def visible(self) -> dict[str, list[Any]]:
        return {
            name: list(values)
            for name, (_, values) in sorted(self.arrays.items())
        }


def generation_scenario(seed: int, case_index: int) -> dict[str, Any]:
    """Stable recipe for one seeded randomized allocator/operation case."""
    import random

    rng = random.Random((seed << 32) ^ case_index)
    test_types = list(REGISTERED_SCALAR_TYPES) + [STRING, OPAQUE_2, OPAQUE_3]
    element_type = test_types[case_index % len(test_types)]
    page_words = rng.randint(4, 31)
    pages = rng.randint(4, 30)
    logical_words = page_words * pages
    physical_frames = rng.randint(1, pages)
    identifier_count = rng.randint(2, 12)
    length_a = rng.randint(0, 4)
    length_b = rng.randint(0, 4)
    cap_a = length_a + rng.randint(0, 4)
    cap_b = length_b + rng.randint(0, 4)
    operation = rng.choice(("push_many", "pop_many", "slice", "concat",
                            "snapshot_write", "copy", "release_order"))
    fragmented_layout = case_index % 5 == 0 and identifier_count >= 6
    return {
        "index": case_index,
        "type": element_type.name,
        "logical_words": logical_words,
        "page_words": page_words,
        "physical_frames": physical_frames,
        "identifier_count": identifier_count,
        "length_a": length_a,
        "capacity_a": cap_a,
        "length_b": length_b,
        "capacity_b": cap_b,
        "operation": operation,
        "fragmented_layout": fragmented_layout,
        "seed": seed,
    }


def random_value(element_type: ElementType, rng: Any, index: int = 0) -> Any:
    if element_type.category == "integer":
        maximum = (3**int(element_type.parameter) - 1) // 2
        values = (-maximum, -1, 0, 1, maximum)
        return values[rng.randrange(len(values))]
    if element_type.category == "trit":
        return (-1, 0, 1)[rng.randrange(3)]
    if element_type.category == "bool":
        return bool(rng.randrange(2))
    if element_type.category == "char":
        return ("\0", "A", "世", "😀")[rng.randrange(4)]
    if element_type.category == "float":
        p, e = element_type.parameter
        _, minimum_normal, emin, emax = _float_bounds(p, e)
        choices = (
            FloatValue.zero(p, e),
            FloatValue.finite(p, e, minimum_normal, emin),
            FloatValue.finite(p, e, -minimum_normal, emin),
            FloatValue.finite(p, e, (3**p - 1) // 2, emax),
            FloatValue.infinity(p, e, 1),
            FloatValue.nan(p, e),
        )
        return choices[rng.randrange(len(choices))]
    if element_type.category == "opaque":
        return tuple(rng.choice((-1, 0, 1)) * (index + word + 1)
                     for word in range(element_type.width_words))
    if element_type.category == "string":
        return None
    raise AssertionError(element_type.category)


def run_randomized_scenarios(count: int, seed: int) -> dict[str, Any]:
    """Execute seeded cases and return deterministic architecture summaries."""
    import random
    if count < 1:
        raise ValueError("Scenario count must be positive.")
    reasons: Counter[str] = Counter()
    operations: Counter[str] = Counter()
    type_counts: Counter[str] = Counter()
    operation_counts: Counter[str] = Counter()
    metrics_total: Counter[str] = Counter()
    failures_preserved = 0
    successful = 0
    peak_words = 0
    peak_frames = 0
    fragmented_cases = 0
    for case_index in range(count):
        scenario = generation_scenario(seed, case_index)
        rng = random.Random((seed << 32) ^ case_index)
        element_type = TYPE_BY_NAME[scenario["type"]]
        heap = HeapModel(scenario["logical_words"], scenario["page_words"],
                         scenario["physical_frames"], scenario["identifier_count"])
        external_handles: list[Handle] = []
        type_counts[element_type.name] += 1
        operation = scenario["operation"]
        operation_counts[operation] += 1
        try:
            if scenario["fragmented_layout"]:
                fragmented_cases += 1
                base, remainder = divmod(scenario["logical_words"], 4)
                extents = [base, base, base, base + remainder]
                blockers = [
                    heap.external_extent(f"obstacle-{block}", extent_size)
                    for block, extent_size in enumerate(extents)
                ]
                for index in (1, 3):
                    heap.release_external(blockers[index])
                external_handles.extend(blockers[index] for index in (0, 2))
            if element_type.category == "string":
                roots = [heap.new_string("a"), heap.new_string("😀"), heap.new_string("")]
                values_a = [roots[rng.randrange(len(roots))] for _ in range(scenario["length_a"])]
                values_b = [roots[rng.randrange(len(roots))] for _ in range(scenario["length_b"])]
            else:
                values_a = [random_value(element_type, rng, i)
                            for i in range(scenario["length_a"])]
                values_b = [random_value(element_type, rng, i + 1)
                            for i in range(scenario["length_b"])]
            heap.create_array("a", element_type, values_a, scenario["capacity_a"])
            heap.create_array("b", element_type, values_b, scenario["capacity_b"])
            oracle = EagerSemantics()
            semantic_a = ["" if value is None else heap._string_text(value)
                          for value in values_a] if element_type.category == "string" else values_a
            semantic_b = ["" if value is None else heap._string_text(value)
                          for value in values_b] if element_type.category == "string" else values_b
            oracle.create("a", element_type, semantic_a)
            oracle.create("b", element_type, semantic_b)
            if operation == "push_many":
                before = heap.fingerprint()
                try:
                    heap.push_many("a", "b", rng.choice((-1, 0, 1, 2, 3)))
                except Reject as error:
                    reasons[error.reason] += 1
                    if before != heap.fingerprint():
                        raise AssertionError("Rejected push_many changed heap state.")
                    failures_preserved += 1
                else:
                    oracle.push_many("a", "b")
                    successful += 1
            elif operation == "pop_many":
                count_pop = rng.randint(0, scenario["length_a"])
                before = heap.fingerprint()
                try:
                    heap.pop_many("a", "tail", count_pop)
                except Reject as error:
                    reasons[error.reason] += 1
                    if before != heap.fingerprint():
                        raise AssertionError("Rejected pop_many changed heap state.")
                    failures_preserved += 1
                else:
                    oracle.pop_many("a", "tail", count_pop)
                    successful += 1
            elif operation == "slice":
                start = rng.randint(0, scenario["length_a"])
                count_slice = rng.randint(0, scenario["length_a"] - start)
                before = heap.fingerprint()
                try:
                    heap.slice("a", "part", start, count_slice)
                except Reject as error:
                    reasons[error.reason] += 1
                    if before != heap.fingerprint():
                        raise AssertionError("Rejected slice changed heap state.")
                    failures_preserved += 1
                else:
                    oracle.slice("a", "part", start, count_slice)
                    successful += 1
            elif operation == "concat":
                before = heap.fingerprint()
                try:
                    heap.concat("a", "b", "joined")
                except Reject as error:
                    reasons[error.reason] += 1
                    if before != heap.fingerprint():
                        raise AssertionError("Rejected concat changed heap state.")
                    failures_preserved += 1
                else:
                    oracle.concat("a", "b", "joined")
                    successful += 1
            elif operation == "snapshot_write":
                heap.snapshot("saved", "a")
                oracle.snapshot("saved", "a")
                if scenario["length_a"]:
                    value = random_value(element_type, rng, 7)
                    if element_type.category == "string":
                        value = values_b[0] if values_b else None
                        value = "" if value is None else heap._string_text(value)
                    before = heap.fingerprint()
                    try:
                        heap.write("a", 0, value if element_type.category != "string" else
                                   (values_b[0] if values_b else None))
                    except Reject as error:
                        reasons[error.reason] += 1
                        if before != heap.fingerprint():
                            raise AssertionError("Rejected snapshot write changed heap state.")
                        failures_preserved += 1
                    else:
                        oracle.write("a", 0, value)
                        successful += 1
                else:
                    successful += 1
            elif operation == "copy":
                heap.copy("a", "copy", deep=element_type.category == "string" and
                          bool(rng.randrange(2)))
                oracle.copy("a", "copy")
                successful += 1
            else:
                heap.alias("alias", "a")
                oracle.alias("alias", "a")
                heap.snapshot("snap", "a")
                oracle.snapshot("snap", "a")
                for name in ("b", "snap", "alias", "a"):
                    if name in heap.names:
                        heap.release(name)
                    if name in oracle.arrays:
                        del oracle.arrays[name]
                successful += 1
            visible = heap.semantic_visible()
            if visible != oracle.visible():
                raise AssertionError(
                    f"Semantic differential mismatch at scenario {case_index}: "
                    f"{visible!r} != {oracle.visible()!r}")
            heap.check_invariants()
            peak_words = max(peak_words, heap.metrics.peak_live_words)
            peak_frames = max(peak_frames, heap.metrics.peak_resident_frames)
        except Reject as error:
            reasons[error.reason] += 1
            heap.check_invariants()
        except Exception as error:
            raise AssertionError(
                f"Unexpected failure in randomized scenario {case_index}: "
                f"{scenario!r}"
            ) from error
        finally:
            for name in list(heap.names):
                heap.release(name)
            for handle in external_handles:
                heap.release_external(handle)
            for handle in list(heap.root_strings):
                heap.release_string_root(handle)
            heap.check_invariants()
            if heap.allocations:
                raise AssertionError("Scenario cleanup left live allocations.")
            if heap.metrics.allocated_words != heap.metrics.reclaimed_words:
                raise AssertionError("Scenario allocation/reclamation totals do not balance.")
            peak_words = max(peak_words, heap.metrics.peak_live_words)
            peak_frames = max(peak_frames, heap.metrics.peak_resident_frames)
            for key, value in vars(heap.metrics).items():
                if key not in ("peak_live_words", "peak_resident_frames"):
                    metrics_total[key] += value
    return {
        "seed": seed,
        "scenarios": count,
        "completed_operations": successful,
        "rejected_operations": sum(reasons.values()),
        "rejection_reasons": dict(sorted(reasons.items())),
        "operation_mix": dict(sorted(operation_counts.items())),
        "fragmented_layout_scenarios": fragmented_cases,
        "type_mix": dict(sorted(type_counts.items())),
        "failed_operation_state_preservation_checks": failures_preserved,
        "peak_live_words_max": peak_words,
        "peak_resident_frames_max": peak_frames,
        "metrics_sum": dict(sorted(metrics_total.items())),
        "all_scenarios_reclaimed": (
            metrics_total["allocated_words"] == metrics_total["reclaimed_words"]
        ),
    }
