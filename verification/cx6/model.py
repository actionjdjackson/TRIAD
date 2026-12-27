"""CX6A candidate only: two-F27 protected array elements.

Reuse the independently developed D7E allocator/ownership model without
changing its public registry, its existing tests, or any production code.
Candidate tag numbers are local to this model, not an ABI assignment.
"""
from pathlib import Path
import sys

# Load under a distinct name: both packages have a model.py.
import importlib.util

spec = importlib.util.spec_from_file_location(
    "d7e_cx6_base_model",
    Path(__file__).resolve().parents[1] / "d7e-4e4cd" / "model.py",
)
assert spec is not None and spec.loader is not None
base = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = base
spec.loader.exec_module(base)

FloatValue = base.FloatValue
Reject = base.Reject


class ComplexElement(base.ElementType):
    def validate(self, value):
        if not isinstance(value, tuple) or len(value) != 2:
            raise ValueError("A complex element must contain two F27 values.")
        for component in value:
            if not isinstance(component, FloatValue) or (
                component.precision, component.exponent_width
            ) != self.parameter:
                raise ValueError("Complex component format mismatch.")
            base.validate_float(component)

    def encode(self, value):
        self.validate(value)
        return tuple(base.encode_float_word(component) for component in value)

    def decode(self, words):
        if len(words) != 2:
            raise ValueError("A complex element requires two storage words.")
        return tuple(base.decode_float_word(*self.parameter, w) for w in words)

    def from_scalar_words(self, words):
        if len(words) != 2 or any(type(w) is not int or w == 0 for w in words):
            raise ValueError("Both scalar F27 words must be strict encodings.")
        # Storage decoder accepts raw zero only as the storage sentinel.
        # Reject it before invoking that decoder on guest registers.
        return self.decode(words)

    def to_scalar_words(self, value):
        self.validate(value)
        # Unlike the protected storage codec, the guest scalar codec
        # emits the actual canonical zero exponent instead of raw zero.
        return tuple(v.exponent * 3**v.precision + v.significand for v in value)

    def zero(self):
        z = FloatValue.zero(*self.parameter)
        return z, z


COMPLEX = ComplexElement("complex", "complex", 2, 32, (18, 9), registered=False)
COMPLEXP = ComplexElement("complexp", "complex", 2, 33, (21, 6), registered=False)
CANDIDATES = {t.tag: t for t in (COMPLEX, COMPLEXP)}


class HeapModel(base.HeapModel):
    """Candidate extension; no modification to the D7E global registry."""

    def _decode_backing_tag(self, backing):
        tag = self._read(self._address(backing, 3))
        if type(tag) is int and abs(tag) in CANDIDATES:
            return CANDIDATES[abs(tag)], tag < 0
        return super()._decode_backing_tag(backing)

    def _typed(self, name, expected_tag):
        _, _, _, t = self._resolve_identity(name)
        if type(expected_tag) is not int or expected_tag != t.tag or t not in CANDIDATES.values():
            self._fail("type_mismatch")
        return t

    def load_pair(self, name, index, expected_tag):
        t = self._typed(name, expected_tag)
        return t.to_scalar_words(self.read(name, index))

    def store_pair(self, name, index, expected_tag, words):
        t = self._typed(name, expected_tag)
        length, _ = self.length_capacity(name)
        if type(index) is not int or not 0 <= index < length:
            self._fail("bounds")
        try:
            value = t.from_scalar_words(words)
        except ValueError:
            self._fail("invalid_float_encoding")
        self.write(name, index, value)
