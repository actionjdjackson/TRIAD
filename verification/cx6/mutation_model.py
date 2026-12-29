"""CX6C independent heap oracle for whole complex-element mutations.

Use the existing word/cell allocator and eager pair lists. Unlike the old
D7E general research model's two-stage exclusive growth experiment, this
variant requires the *entire* new image to fit before releasing any old
extent. The old D7E and CX6A/B fixture generators are unchanged.
"""
from model import HeapModel, Reject, base

MAXIMUM = (729**3 - base.BACKING_HEADER_WORDS - base.IDENTITY_WORDS) // 2
RESOURCE = ("logical_exhaustion", "fragmentation", "physical_frame_exhaustion",
            "identifier_exhaustion", "memory_limit_exceeded")


class MutationHeapModel(HeapModel):
    def _descriptor(self, name, tag):
        t = self._typed(name, tag)
        identity, backing, allocation, _ = self._resolve_identity(name)
        return identity, backing, allocation, t

    def _finish(self):
        self.metrics.successful_operations += 1
        self.check_invariants()

    def _replace(self, identity, backing, t, values, capacity, fixed):
        if self._backing_owners(backing) > 1:
            self._commit_replacement(identity, backing, t, values, capacity, fixed)
            return
        old = self.allocations[backing]
        size = base.BACKING_HEADER_WORDS + 2 * capacity
        assert size > old.size
        start, = self._extent_plan((size,))
        # Build the whole final sparse image separately. Do not borrow a
        # source frame even if it would become free after relocation.
        image = {start: 1, start + 1: len(values), start + 2: capacity,
                 start + 3: self._tag_word(t, fixed)}
        for i, value in enumerate(values):
            for component, word in enumerate(t.encode(value)):
                if word:
                    image[start + base.BACKING_HEADER_WORDS + 2*i + component] = word
        self._preflight_frames(self._needed_write_addresses(image))
        self._take_extent(start, size)
        for page in self._allocation_pages(start, size):
            self.page_owners[page] += 1
        self.allocations[backing] = base.Allocation(backing, start, size, "backing", t)
        self.metrics.allocated_words += size
        for address, word in image.items():
            self._write(address, word)
        for address in range(old.start, old.start + old.size):
            self.cells.pop(address, None)
        for page in self._allocation_pages(old.start, old.size):
            self.page_owners[page] -= 1
            if self.page_owners[page] == 0:
                del self.page_owners[page]
                self.resident_pages.discard(page)
        self._insert_free_extent(old.start, old.size)
        self.metrics.reclaimed_words += old.size
        self.metrics.physical_growth_operations += 1

    def reserve(self, name, minimum, tag):
        identity, backing, _, t = self._descriptor(name, tag)
        length, capacity = self.length_capacity(name)
        if minimum < 0:
            self._fail("invalid_allocation_size")
        if minimum > capacity:
            if self._is_fixed(backing, t):
                self._fail("bounds")
            if minimum > MAXIMUM:
                self._fail("memory_limit_exceeded")
            self._replace(identity, backing, t, self._values(backing, t), minimum, False)
        self._finish()

    def _append(self, name, incoming, tag, policy):
        identity, backing, _, t = self._descriptor(name, tag)
        length, capacity = self.length_capacity(name)
        required = length + len(incoming)
        if not incoming:
            self._finish()
            return
        if required > MAXIMUM:
            self._fail("memory_limit_exceeded")
        fixed = self._is_fixed(backing, t)
        if required > capacity and (fixed or policy == 0):
            self._fail("bounds")
        if required <= capacity and self._backing_owners(backing) == 1:
            start = self._address(backing, base.BACKING_HEADER_WORDS + 2*length)
            words = [word for value in incoming for word in t.encode(value)]
            self._preflight_frames([*range(start, start + len(words)), self._address(backing, 1)])
            for address, word in zip(range(start, start + len(words)), words):
                self._write(address, word, explicit_zero=True)
            self._write(self._address(backing, 1), required)
            self._finish()
            return
        combined = self._values(backing, t) + incoming
        candidates = ([max(capacity, required)] if policy == "exact" else
                      self._growth_candidates(capacity, required, policy, MAXIMUM))
        for candidate in candidates:
            try:
                self._replace(identity, backing, t, combined, candidate, fixed)
                self._finish()
                return
            except Reject as error:
                if error.reason not in RESOURCE:
                    raise
        self._fail("memory_limit_exceeded")

    def push_pair(self, name, tag, words, policy):
        t = self._typed(name, tag)
        length, capacity = self.length_capacity(name)
        backing = self.backing_handle(name)
        if length == capacity and (policy == 0 or self._is_fixed(backing, t)):
            self._fail("bounds")
        try:
            value = t.from_scalar_words(words)
        except ValueError:
            self._fail("invalid_float_encoding")
        self._append(name, [value], tag, policy)

    def push_many_pairs(self, name, source, tag, policy):
        if policy not in (-1, 0, 1, 2, 3):
            self._fail("invalid_policy")
        self._typed(name, tag)
        t = self._typed(source, tag)
        self._append(name, self._values(self.backing_handle(source), t), tag, policy)

    def pop_pair(self, name, tag):
        identity, backing, _, t = self._descriptor(name, tag)
        length, capacity = self.length_capacity(name)
        if not length:
            self._fail("bounds")
        values = self._values(backing, t)
        removed = values[-1]
        if self._backing_owners(backing) > 1:
            self._replace(identity, backing, t, values[:-1], capacity, self._is_fixed(backing, t))
        else:
            start = self._address(backing, base.BACKING_HEADER_WORDS + 2*(length-1))
            self._write(start, 0)
            self._write(start + 1, 0)
            self._write(self._address(backing, 1), length - 1)
        self._finish()
        return t.to_scalar_words(removed)

    def clear(self, name, tag):
        identity, backing, _, t = self._descriptor(name, tag)
        length, capacity = self.length_capacity(name)
        if length:
            if self._backing_owners(backing) > 1:
                self._replace(identity, backing, t, [], capacity, self._is_fixed(backing, t))
            else:
                start = self._address(backing, base.BACKING_HEADER_WORDS)
                for address in range(start, start + 2*length):
                    self._write(address, 0)
                self._write(self._address(backing, 1), 0)
        self._finish()

    def shrink(self, name, tag):
        identity, backing, allocation, t = self._descriptor(name, tag)
        length, capacity = self.length_capacity(name)
        if length == capacity:
            self._finish()
            return
        if self._is_fixed(backing, t):
            self._fail("bounds")
        if self._backing_owners(backing) > 1:
            self._replace(identity, backing, t, self._values(backing, t), length, False)
        else:
            size = base.BACKING_HEADER_WORDS + 2*length
            tail = allocation.start + size
            for address in range(tail, allocation.start + allocation.size):
                self.cells.pop(address, None)
            old_pages = self._allocation_pages(allocation.start, allocation.size)
            new_pages = self._allocation_pages(allocation.start, size)
            for page in old_pages - new_pages:
                self.page_owners[page] -= 1
                if self.page_owners[page] == 0:
                    del self.page_owners[page]
                    self.resident_pages.discard(page)
            self._insert_free_extent(tail, allocation.size - size)
            self.allocations[backing] = base.Allocation(backing, allocation.start, size, "backing", t)
            self.metrics.reclaimed_words += allocation.size - size
            self._write(self._address(backing, 2), length)
        self._finish()
