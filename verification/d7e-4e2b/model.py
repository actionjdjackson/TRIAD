"""Independent reference models for primitive-array identity and COW tests.

This module intentionally has no TRIAD VM adapter. Header words, allocation
extents, and resident pages are modeled here rather than read from production
code.
"""

from __future__ import annotations

from dataclasses import dataclass
from enum import Enum
from typing import Any, Iterable


IDENTITY_WORDS = 2
BACKING_HEADER_WORDS = 4
MAX_OWNERSHIP_COUNT = (3**27 - 1) // 2


@dataclass(frozen=True)
class ValueType:
    name: str
    category: str
    width: int | None = None
    protected_tag: int | None = None

    def validate(self, value: Any) -> None:
        if self.category == "integer":
            assert self.width is not None
            maximum = (3**self.width - 1) // 2
            if type(value) is not int or not -maximum <= value <= maximum:
                raise ValueError(f"{value!r} is outside {self.name}")
            return
        if self.category == "trit":
            if type(value) is not int or value not in (-1, 0, 1):
                raise ValueError(f"{value!r} is outside trit")
            return
        if self.category == "bool":
            if type(value) is not bool:
                raise ValueError(f"{value!r} is not bool")
            return
        if self.category == "char":
            if (type(value) is not str or len(value) != 1
                    or 0xD800 <= ord(value) <= 0xDFFF):
                raise ValueError(f"{value!r} is not one Unicode scalar")
            return
        raise AssertionError(f"Unknown value category: {self.category}")

    def to_word(self, value: Any) -> int:
        self.validate(value)
        if self.category == "bool":
            return int(value)
        if self.category == "char":
            return ord(value)
        return value

    def from_word(self, value: int) -> Any:
        if self.category == "bool":
            if value not in (0, 1):
                raise AssertionError(f"Invalid modeled bool word: {value}")
            return bool(value)
        if self.category == "char":
            scalar = chr(value)
            self.validate(scalar)
            return scalar
        self.validate(value)
        return value


INTEGER_TYPES = tuple(
    ValueType(f"ti<{width}>", "integer", width, width)
    for width in range(1, 28)
)
TRIT_TYPE = ValueType("trit", "trit", protected_tag=28)
BOOL_TYPE = ValueType("bool", "bool", protected_tag=29)
CHAR_TYPE = ValueType("char", "char", protected_tag=81)
ALL_TYPES = (*INTEGER_TYPES, TRIT_TYPE, BOOL_TYPE, CHAR_TYPE)
TYPE_BY_NAME = {value_type.name: value_type for value_type in ALL_TYPES}


class FailureReason(str, Enum):
    LOGICAL_EXHAUSTION = "logical_exhaustion"
    PHYSICAL_FRAME_EXHAUSTION = "physical_frame_exhaustion"
    IDENTIFIER_EXHAUSTION = "identifier_exhaustion"
    FRAGMENTATION = "fragmentation"


class ResourceFailure(RuntimeError):
    def __init__(self, reason: FailureReason):
        self.reason = reason
        super().__init__(reason.value)


class UnmappedProtectedType(RuntimeError):
    """Semantic type has no protected primitive tag in this checkout."""


@dataclass(frozen=True, order=True)
class Handle:
    identifier: int
    generation: int


@dataclass(frozen=True)
class Allocation:
    handle: Handle
    start: int
    size: int
    kind: str
    value_type: ValueType | None = None


@dataclass(frozen=True)
class AllocationPlan:
    starts: tuple[int, ...]
    identifiers: tuple[int, ...]
    sizes: tuple[int, ...]


class EagerOracle:
    """Simple observable semantics: aliases share a list; snapshots copy it."""

    def __init__(self) -> None:
        self.bindings: dict[str, tuple[ValueType, list[Any]]] = {}

    def create(self, name: str, value_type: ValueType, values: Iterable[Any]) -> None:
        self._new_name(name)
        copied = list(values)
        for value in copied:
            value_type.validate(value)
        self.bindings[name] = (value_type, copied)

    def alias(self, destination: str, source: str) -> None:
        self._new_name(destination)
        self.bindings[destination] = self.bindings[source]

    def snapshot(self, destination: str, source: str) -> None:
        self._new_name(destination)
        value_type, values = self.bindings[source]
        self.bindings[destination] = (value_type, values.copy())

    def read(self, name: str, index: int) -> Any:
        _, values = self.bindings[name]
        if index < 0 or index >= len(values):
            raise IndexError(index)
        return values[index]

    def write(self, name: str, index: int, value: Any) -> None:
        value_type, values = self.bindings[name]
        value_type.validate(value)
        if index < 0 or index >= len(values):
            raise IndexError(index)
        values[index] = value

    def release(self, name: str) -> None:
        del self.bindings[name]

    def visible(self) -> dict[str, list[Any]]:
        return {name: values.copy() for name, (_, values) in sorted(self.bindings.items())}

    def _new_name(self, name: str) -> None:
        if name in self.bindings:
            raise ValueError(f"Binding already exists: {name}")


class PrimitiveArrayHeapModel:
    """Protected-layout/COW model with authoritative count and link words.

    This models the signed tags for ti<1..27>, trit, bool, and char.
    """

    def __init__(
        self,
        logical_words: int = 4096,
        page_words: int = 729,
        physical_frames: int = 64,
        identifier_count: int = 256,
    ) -> None:
        if logical_words <= 0 or page_words <= 0 or physical_frames < 0 or identifier_count < 0:
            raise ValueError("Heap geometry and identifier count must be nonnegative and nonempty")
        self.logical_words = logical_words
        self.page_words = page_words
        self.physical_frames = physical_frames
        self.free_extents: list[tuple[int, int]] = [(0, logical_words)]
        self.free_identifiers = set(range(identifier_count))
        self.generations = [0] * identifier_count
        self.allocations: dict[Handle, Allocation] = {}
        self.names: dict[str, Handle] = {}
        self.external_handles: dict[str, Handle] = {}
        self.words: dict[int, object] = {}
        self.page_owners: dict[int, int] = {}
        self.resident_pages: set[int] = set()
        self.detachment_count = 0

    @property
    def live_words(self) -> int:
        return sum(allocation.size for allocation in self.allocations.values())

    @property
    def live_count(self) -> int:
        return len(self.allocations)

    def create(
        self,
        name: str,
        value_type: ValueType,
        values: Iterable[Any],
        capacity: int | None = None,
        fixed: bool = False,
    ) -> None:
        self._new_name(name)
        self._require_protected_type(value_type)
        items = list(values)
        for value in items:
            value_type.validate(value)
        actual_capacity = len(items) if capacity is None else capacity
        if type(actual_capacity) is not int or actual_capacity < len(items):
            raise ValueError("Capacity must be an integer at least as large as length")
        backing_size = BACKING_HEADER_WORDS + actual_capacity
        plan = self._plan_allocations((backing_size, IDENTITY_WORDS))
        backing_start, identity_start = plan.starts
        backing_handle, identity_handle = self._planned_handles(plan)
        tag = value_type.protected_tag
        assert tag is not None
        backing_words: dict[int, object] = {0: 1, 3: -tag if fixed else tag}
        if items:
            backing_words[1] = len(items)
        if actual_capacity:
            backing_words[2] = actual_capacity
        for index, value in enumerate(items):
            raw = value_type.to_word(value)
            if raw != 0:
                backing_words[BACKING_HEADER_WORDS + index] = raw
        identity_words = {0: 1, 1: backing_handle}
        writes = self._new_write_addresses(plan, (backing_words, identity_words))
        self._require_frames(writes)
        self._commit_allocations(plan, ("primitive_backing", "identity"), (value_type, None))
        self._apply_new_words(backing_handle, backing_words)
        self._apply_new_words(identity_handle, identity_words)
        self.names[name] = identity_handle
        self.check_invariants()

    def alias(self, destination: str, source: str) -> None:
        self._new_name(destination)
        identity = self._identity(source)
        count_address = self._address(identity)
        count = self._integer_word(count_address)
        self._checked_count(count + 1)
        self._write_existing(count_address, count + 1)
        self.names[destination] = identity
        self.check_invariants()

    def snapshot(self, destination: str, source: str) -> None:
        self._new_name(destination)
        old_identity = self._identity(source)
        backing = self._backing(old_identity)
        owner_address = self._address(backing)
        owner_count = self._integer_word(owner_address)
        self._checked_count(owner_count + 1)
        plan = self._plan_allocations((IDENTITY_WORDS,))
        new_identity = self._planned_handles(plan)[0]
        new_identity_words = {0: 1, 1: backing}
        patches = {owner_address: owner_count + 1}
        writes = self._new_write_addresses(plan, (new_identity_words,)) | set(patches)
        self._require_frames(writes)
        self._commit_allocations(plan, ("identity",), (None,))
        self._apply_new_words(new_identity, new_identity_words)
        self.words.update(patches)
        self.names[destination] = new_identity
        self.check_invariants()

    def read(self, name: str, index: int) -> Any:
        backing = self._backing(self._identity(name))
        length = self._integer_word(self._address(backing) + 1)
        if index < 0 or index >= length:
            raise IndexError(index)
        value_type = self._backing_type(backing)
        raw = self.words.get(self._address(backing) + BACKING_HEADER_WORDS + index, 0)
        assert type(raw) is int
        return value_type.from_word(raw)

    def write(self, name: str, index: int, value: Any) -> None:
        identity = self._identity(name)
        backing = self._backing(identity)
        value_type = self._backing_type(backing)
        raw = value_type.to_word(value)
        backing_start = self._address(backing)
        length = self._integer_word(backing_start + 1)
        if index < 0 or index >= length:
            raise IndexError(index)
        backing_owners = self._integer_word(backing_start)
        if backing_owners == 1:
            self._write_existing(backing_start + BACKING_HEADER_WORDS + index, raw)
            self.check_invariants()
            return

        capacity = self._integer_word(backing_start + 2)
        signed_tag = self._integer_word(backing_start + 3)
        replacement_words: dict[int, object] = {0: 1, 3: signed_tag}
        if length:
            replacement_words[1] = length
        if capacity:
            replacement_words[2] = capacity
        for slot in range(length):
            old_raw = self.words.get(backing_start + BACKING_HEADER_WORDS + slot, 0)
            assert type(old_raw) is int
            copied = raw if slot == index else old_raw
            if copied != 0:
                replacement_words[BACKING_HEADER_WORDS + slot] = copied

        plan = self._plan_allocations((BACKING_HEADER_WORDS + capacity,))
        replacement = self._planned_handles(plan)[0]
        identity_address = self._address(identity)
        patches = {
            identity_address + 1: replacement,
            backing_start: backing_owners - 1,
        }
        writes = self._new_write_addresses(plan, (replacement_words,)) | set(patches)
        self._require_frames(writes)
        self._commit_allocations(plan, ("primitive_backing",), (value_type,))
        self._apply_new_words(replacement, replacement_words)
        self.words.update(patches)
        self.detachment_count += 1
        self.check_invariants()

    def release(self, name: str) -> None:
        identity = self._identity(name)
        identity_start = self._address(identity)
        identity_refs = self._integer_word(identity_start)
        if identity_refs > 1:
            self.words[identity_start] = identity_refs - 1
            del self.names[name]
            self.check_invariants()
            return

        backing = self._backing(identity)
        backing_start = self._address(backing)
        backing_refs = self._integer_word(backing_start)
        del self.names[name]
        if backing_refs == 1:
            self._free_allocation(backing)
        else:
            self.words[backing_start] = backing_refs - 1
        self._free_allocation(identity)
        self.check_invariants()

    def reserve_external(self, name: str, words: int) -> Handle:
        if name in self.external_handles or name in self.names:
            raise ValueError(f"Allocation label already exists: {name}")
        plan = self._plan_allocations((words,))
        handle = self._planned_handles(plan)[0]
        self._require_frames(())
        self._commit_allocations(plan, ("external",), (None,))
        self.external_handles[name] = handle
        self.check_invariants()
        return handle

    def write_external(self, name: str, offset: int, value: int) -> None:
        handle = self.external_handles[name]
        allocation = self.allocations[handle]
        if allocation.kind != "external" or not 0 <= offset < allocation.size:
            raise ValueError("Expected an in-bounds external allocation")
        self._write_existing(allocation.start + offset, value)
        self.check_invariants()

    def release_external(self, name: str) -> None:
        handle = self.external_handles.pop(name)
        if self.allocations[handle].kind != "external":
            raise ValueError("Not an external allocation")
        self._free_allocation(handle)
        self.check_invariants()

    def identity_handle(self, name: str) -> Handle:
        return self._identity(name)

    def backing_handle(self, name: str) -> Handle:
        return self._backing(self._identity(name))

    def identity_reference_count(self, name: str) -> int:
        return self._integer_word(self._address(self._identity(name)))

    def backing_owner_count(self, name: str) -> int:
        return self._integer_word(self._address(self._backing(self._identity(name))))

    def capacity(self, name: str) -> int:
        return self._integer_word(self._address(self._backing(self._identity(name))) + 2)

    def visible(self) -> dict[str, list[Any]]:
        return {name: [self.read(name, i) for i in range(self._length(name))]
                for name in sorted(self.names) if self.allocations[self.names[name]].kind == "identity"}

    def check_invariants(self) -> None:
        extents = sorted((item.start, item.start + item.size) for item in self.allocations.values())
        cursor = 0
        for start, end in extents:
            if start < cursor or end <= start or end > self.logical_words:
                raise AssertionError("Overlapping or invalid live extent")
            cursor = end
        free = sorted(self.free_extents)
        merged: list[tuple[int, int]] = []
        for start, size in free:
            if size <= 0 or start < 0 or start + size > self.logical_words:
                raise AssertionError("Invalid free extent")
            if merged and merged[-1][0] + merged[-1][1] >= start:
                raise AssertionError("Free extents overlap or are not coalesced")
            merged.append((start, size))
        partitions = sorted(
            [(start, end) for start, end in extents]
            + [(start, start + size) for start, size in free]
        )
        if partitions:
            if partitions[0][0] != 0 or partitions[-1][1] != self.logical_words:
                raise AssertionError("Logical address space is not fully accounted for")
            if any(left[1] != right[0] for left, right in zip(partitions, partitions[1:])):
                raise AssertionError("Logical address-space partition has a gap")
        elif self.logical_words:
            raise AssertionError("Empty partition for nonempty logical memory")

        expected_page_owners: dict[int, int] = {}
        for item in self.allocations.values():
            first = item.start // self.page_words
            last = (item.start + item.size - 1) // self.page_words
            for page in range(first, last + 1):
                expected_page_owners[page] = expected_page_owners.get(page, 0) + 1
        if expected_page_owners != self.page_owners:
            raise AssertionError("Page mapping ownership does not match live extents")
        if not self.resident_pages <= self.page_owners.keys():
            raise AssertionError("A resident page has no logical mapping")
        if len(self.resident_pages) > self.physical_frames:
            raise AssertionError("Physical frame limit exceeded")
        if self.live_words + sum(size for _, size in self.free_extents) != self.logical_words:
            raise AssertionError("Logical word accounting mismatch")

        identities: dict[Handle, int] = {}
        backing_owners: dict[Handle, int] = {}
        for name, handle in self.names.items():
            item = self.allocations.get(handle)
            if item is None or item.kind != "identity":
                raise AssertionError(f"Binding {name} has a stale/non-identity handle")
            identities[handle] = identities.get(handle, 0) + 1
        for handle, item in self.allocations.items():
            if item.kind == "identity":
                start = item.start
                if self._integer_word(start) != identities.get(handle, 0):
                    raise AssertionError("Identity count word disagrees with live aliases")
                backing = self.words.get(start + 1)
                if not isinstance(backing, Handle):
                    raise AssertionError("Identity backing link is invalid")
                backing_item = self.allocations.get(backing)
                if backing_item is None or backing_item.kind != "primitive_backing":
                    raise AssertionError("Identity points to a non-primitive backing")
                backing_owners[backing] = backing_owners.get(backing, 0) + 1
        for label, handle in self.external_handles.items():
            item = self.allocations.get(handle)
            if item is None or item.kind != "external":
                raise AssertionError(f"External allocation {label} has a stale handle")
        for handle, item in self.allocations.items():
            if item.kind == "primitive_backing":
                start = item.start
                owners = self._integer_word(start)
                length = self._integer_word(start + 1)
                capacity = self._integer_word(start + 2)
                tag = self._integer_word(start + 3)
                if owners <= 0 or not 0 <= length <= capacity:
                    raise AssertionError("Invalid primitive backing header")
                value_type = item.value_type
                if value_type is None or value_type.protected_tag is None or abs(tag) != value_type.protected_tag:
                    raise AssertionError("Primitive backing type tag mismatch")
                if owners != backing_owners.get(handle, 0):
                    raise AssertionError("Backing count word disagrees with owning identities")
                for index in range(length):
                    raw = self.words.get(start + BACKING_HEADER_WORDS + index, 0)
                    assert type(raw) is int
                    value_type.from_word(raw)
            elif item.kind not in {"external", "identity"}:
                raise AssertionError(f"Unexpected allocation kind: {item.kind}")

        kinds = {item.kind for item in self.allocations.values()}
        if "child" in kinds or any(item.kind not in {"identity", "primitive_backing", "external"} for item in self.allocations.values()):
            raise AssertionError("Primitive array operation allocated child objects")
        for address, word in self.words.items():
            if not any(item.start <= address < item.start + item.size for item in self.allocations.values()):
                raise AssertionError("Word survives outside a live allocation")
            if word == 0:
                raise AssertionError("Zero words are represented by demand-zero absence")

    def fingerprint(self) -> tuple[Any, ...]:
        allocations = tuple(sorted(
            (h.identifier, h.generation, a.start, a.size, a.kind,
             a.value_type.name if a.value_type else None)
            for h, a in self.allocations.items()
        ))
        words = tuple(sorted((address, repr(value)) for address, value in self.words.items()))
        return (
            tuple(sorted(self.free_extents)),
            tuple(sorted(self.free_identifiers)),
            tuple(self.generations),
            allocations,
            tuple(sorted(self.names.items())),
            tuple(sorted(self.external_handles.items())),
            words,
            tuple(sorted(self.page_owners.items())),
            tuple(sorted(self.resident_pages)),
            self.detachment_count,
        )

    def _length(self, name: str) -> int:
        backing = self._backing(self._identity(name))
        return self._integer_word(self._address(backing) + 1)

    def _identity(self, name: str) -> Handle:
        handle = self.names[name]
        item = self.allocations.get(handle)
        if item is None or item.kind != "identity":
            raise AssertionError("Name does not hold a live identity")
        return handle

    def _backing(self, identity: Handle) -> Handle:
        link = self.words.get(self._address(identity) + 1)
        if not isinstance(link, Handle):
            raise AssertionError("Identity has an invalid backing link")
        item = self.allocations.get(link)
        if item is None or item.kind != "primitive_backing":
            raise AssertionError("Identity links to an invalid backing")
        return link

    def _backing_type(self, backing: Handle) -> ValueType:
        value_type = self.allocations[backing].value_type
        if value_type is None:
            raise AssertionError("Backing has no trusted primitive type")
        return value_type

    def _address(self, handle: Handle) -> int:
        item = self.allocations.get(handle)
        if item is None:
            raise AssertionError(f"Stale handle: {handle}")
        return item.start

    def _integer_word(self, address: int) -> int:
        value = self.words.get(address, 0)
        if type(value) is not int:
            raise AssertionError(f"Expected an integer modeled word at {address}")
        return value

    @staticmethod
    def _checked_count(count: int) -> None:
        if not 1 <= count <= MAX_OWNERSHIP_COUNT:
            raise OverflowError("Modeled ownership count overflow")

    @staticmethod
    def _require_protected_type(value_type: ValueType) -> None:
        if value_type.protected_tag is None:
            raise UnmappedProtectedType(
                f"{value_type.name} has no approved protected primitive tag"
            )

    def _new_name(self, name: str) -> None:
        if name in self.names:
            raise ValueError(f"Binding already exists: {name}")

    def _plan_allocations(self, sizes: tuple[int, ...]) -> AllocationPlan:
        if not sizes or any(type(size) is not int or size <= 0 for size in sizes):
            raise ValueError("Allocation sizes must be positive integers")
        if len(self.free_identifiers) < len(sizes):
            raise ResourceFailure(FailureReason.IDENTIFIER_EXHAUSTION)
        free = list(self.free_extents)
        starts: list[int] = []
        for size in sizes:
            for index, (start, available) in enumerate(free):
                if size <= available:
                    starts.append(start)
                    if size == available:
                        del free[index]
                    else:
                        free[index] = (start + size, available - size)
                    break
            else:
                total_free = sum(available for _, available in self.free_extents)
                reason = (FailureReason.LOGICAL_EXHAUSTION
                          if total_free < sum(sizes) else FailureReason.FRAGMENTATION)
                raise ResourceFailure(reason)
        identifiers = tuple(sorted(self.free_identifiers)[:len(sizes)])
        return AllocationPlan(tuple(starts), identifiers, sizes)

    def _planned_handles(self, plan: AllocationPlan) -> tuple[Handle, ...]:
        return tuple(Handle(identifier, self.generations[identifier])
                     for identifier in plan.identifiers)

    def _new_write_addresses(
        self,
        plan: AllocationPlan,
        relative_words: tuple[dict[int, object], ...],
    ) -> set[int]:
        if len(plan.starts) != len(relative_words):
            raise AssertionError("Allocation/write plan arity mismatch")
        return {
            start + offset
            for start, words in zip(plan.starts, relative_words)
            for offset in words
        }

    def _require_frames(self, addresses: Iterable[int]) -> None:
        needed = {address // self.page_words for address in addresses
                  if address // self.page_words not in self.resident_pages}
        if len(needed) > self.physical_frames - len(self.resident_pages):
            raise ResourceFailure(FailureReason.PHYSICAL_FRAME_EXHAUSTION)

    def _commit_allocations(
        self,
        plan: AllocationPlan,
        kinds: tuple[str, ...],
        value_types: tuple[ValueType | None, ...],
    ) -> tuple[Handle, ...]:
        if not (len(plan.starts) == len(plan.identifiers) == len(kinds) == len(value_types)):
            raise AssertionError("Allocation plan arity mismatch")
        handles = self._planned_handles(plan)
        # Commit allocations in plan order; every start has a matching size.
        for start, identifier, handle, kind, value_type, size in zip(
            plan.starts, plan.identifiers, handles, kinds, value_types, plan.sizes
        ):
            self._consume_extent(start, size)
            self.free_identifiers.remove(identifier)
            self.allocations[handle] = Allocation(handle, start, size, kind, value_type)
            first = start // self.page_words
            last = (start + size - 1) // self.page_words
            for page in range(first, last + 1):
                self.page_owners[page] = self.page_owners.get(page, 0) + 1
        return handles

    def _apply_new_words(self, handle: Handle, words: dict[int, object]) -> None:
        start = self._address(handle)
        for offset, value in words.items():
            address = start + offset
            self._store_word(address, value)
            self.resident_pages.add(address // self.page_words)

    def _write_existing(self, address: int, value: object) -> None:
        self._require_frames((address,))
        self._store_word(address, value)
        self.resident_pages.add(address // self.page_words)

    def _store_word(self, address: int, value: object) -> None:
        if value == 0:
            self.words.pop(address, None)
        else:
            self.words[address] = value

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
        raise AssertionError("Planned extent is no longer free")

    def _free_allocation(self, handle: Handle) -> None:
        item = self.allocations.pop(handle)
        for address in range(item.start, item.start + item.size):
            self.words.pop(address, None)
        first = item.start // self.page_words
        last = (item.start + item.size - 1) // self.page_words
        for page in range(first, last + 1):
            count = self.page_owners[page] - 1
            if count == 0:
                del self.page_owners[page]
                self.resident_pages.discard(page)
            else:
                self.page_owners[page] = count
        self.generations[handle.identifier] += 1
        self.free_identifiers.add(handle.identifier)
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
