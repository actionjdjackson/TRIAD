class InputError(Exception): pass
class ArithmeticOverflow(Exception): pass

class Trit(int):
    def __new__(cls, n):
        if not -1 <= n <= 1: raise InputError('trit out of range')
        return super().__new__(cls, n)

class Ti2(int):
    def __new__(cls, n):
        if not -4 <= n <= 4: raise InputError('ti2 out of range')
        return super().__new__(cls, n)

    def __add__(self, other):
        n = int(self) + int(other)
        if not -4 <= n <= 4: raise ArithmeticOverflow('ti2 addition overflow')
        return Ti2(n)


def choose(s, start, mark):
    def arm(label, operation):
        mark(label)
        return operation()
    def selected():
        return (arm('negative', lambda: start + Ti2(-1)) if s < 0 else
                arm('zero', lambda: Ti2(0)) if s == 0 else
                arm('positive', lambda: start + Ti2(1)))
    selected()
    return selected()


def standard(a, b): return min(a, b)
def consensus(a, b): return a if a == b else Trit(0)


def scoped(a, b, emit):
    policy = standard
    emit(policy(a, b))
    def inner(policy):
        emit(policy(a, b))
        def nested(policy): emit(policy(a, b))
        nested(standard)
        emit(policy(a, b))
    inner(consensus)
    emit(policy(a, b))


def construct(contract, a, b):
    if contract == 'B01': return Ti2(a), Ti2(b)
    if contract == 'B02': return Trit(a), Ti2(b)
    if contract == 'B03': return Trit(a), Trit(b)
    raise ValueError('unknown contract')


def execute(contract, mode, a, b, emit):
    if (contract, mode) == ('B01', 'add'): return a + b
    if contract == 'B02' and mode in ('select', 'trace'):
        return choose(a, b, emit if mode == 'trace' else lambda _: None)
    if contract == 'B03':
        if mode == 'std': return standard(a, b)
        if mode == 'Consensus': return consensus(a, b)
        if mode == 'scope': return scoped(a, b, emit)
    raise ValueError('unknown mode')
