"""Independent stack oracle: dense logical live stack, flat residency by distance from top."""
import random
from collections import Counter

W = 729
TOP = 387420489
CAP = 6
SEED = 20261227
ROWS = 180
SCENARIOS = 8


class Model:
    def __init__(self):
        self.values = []  # index zero is SP, not a page offset
        self.resident = set()  # page distance from top: 1 is highest
        self.blocker = False  # raw page five below top, reservation only
        self.fail_after = None

    def pages(self):
        return (len(self.values) + W - 1) // W

    def state(self):
        nonzero = ','.join(f'{i}={v}' for i, v in enumerate(self.values) if v)
        resident = ','.join(map(str, sorted(self.resident)))
        return f'{len(self.values)}|{2+self.pages()+self.blocker}|{2+len(self.resident)}|{int(self.blocker)}|{resident}|{nonzero}'

    def rent(self, missing):
        # Stage rentals, publishing only after all succeed.
        for _ in sorted(missing, reverse=True):
            if self.fail_after == 0:
                self.fail_after = None
                return False
            if self.fail_after is not None:
                self.fail_after -= 1
        self.resident.update(missing)
        return True

    def span(self, offset, count):
        return 0 <= offset <= len(self.values) and 0 <= count <= len(self.values)-offset

    def page(self, offset):
        return (len(self.values)-offset-1)//W + 1

    def apply(self, op, a, b, n):
        result = 0
        if op == 'resize':
            if not 0 <= a <= TOP-W:
                return 'StackBounds', result
            pages = (a+W-1)//W
            if pages > self.pages():
                if self.blocker and self.pages() < 5 <= pages+1:
                    return 'StackBounds', result
                # code occupies two low pages, with an unmapped guard below stack
                if pages >= TOP//W-2:
                    return 'StackBounds', result
                if 2+pages+self.blocker > CAP:
                    return 'MemoryLimitExceeded', result
            if a >= len(self.values):
                self.values = [0]*(a-len(self.values)) + self.values
            else:
                self.values = self.values[len(self.values)-a:]
                self.resident = {p for p in self.resident if p <= pages}
        elif op == 'map':
            if self.pages()+1 == 5:
                return 'StackBounds', result
            if self.pages() >= 5 or self.blocker:
                return 'ObjectBusy', result
            if 2+self.pages() == CAP:
                return 'MemoryLimitExceeded', result
            self.blocker = True
        elif op == 'release':
            if not self.blocker:
                return 'InvalidHandle', result
            self.blocker = False
        elif op == 'fail':
            self.fail_after = a
        elif op == 'read':
            if not self.span(a, 1):
                return 'StackBounds', result
            result = self.values[a]
        elif op == 'write':
            if not self.span(a, 1):
                return 'StackBounds', result
            if not self.rent({self.page(a)}-self.resident):
                return 'MemoryLimitExceeded', result
            self.values[a] = b
        elif op == 'copy':
            if not self.span(a, n) or not self.span(b, n):
                return 'StackBounds', result
            if n:
                missing = {self.page(i) for i in range(b,b+n)}-self.resident
                if not self.rent(missing):
                    return 'MemoryLimitExceeded', result
                self.values[b:b+n] = self.values[a:a+n]
        else:
            raise ValueError(op)
        return 'Success', result


PREFIX = [
    ('map',0,0,0), ('resize',4*W-1,0,0), ('resize',3*W-2,0,0),
    ('write',3*W-3,91,0), ('fail',1,0,0), ('copy',W-2,0,W),
    ('copy',W-2,0,W), ('write',W+1,43,0), ('resize',2*W-4,0,0),
    ('resize',3*W-2,0,0), ('resize',0,0,0), ('release',0,0,0),
    ('resize',4*W,0,0), ('resize',5*W,0,0), ('map',0,0,0),
    ('resize',0,0,0),
]


def fixture():
    rng = random.Random(SEED)
    for scenario in range(SCENARIOS):
        model = Model()
        for step in range(ROWS):
            if step < len(PREFIX):
                op,a,b,n = PREFIX[step]
            else:
                op = rng.choices(['resize','map','release','fail','read','write','copy'],
                                 [27,8,8,5,12,20,20])[0]
                a = b = n = 0
                size = len(model.values)
                points = [-1,0,1,W-1,W,W+1,size-1,size,size+1, rng.randrange(-1,size+2)]
                if op == 'resize':
                    a = rng.choice([-1,0,1,W-1,W,W+1,2*W-1,2*W,2*W+1,3*W-2,3*W,4*W,5*W,TOP])
                elif op == 'fail':
                    a = rng.randrange(3)
                elif op == 'read':
                    a = rng.choice(points)
                elif op == 'write':
                    a,b = rng.choice(points),rng.randrange(-99,100)
                elif op == 'copy':
                    a,b,n = rng.choice(points),rng.choice(points),rng.choice([-1,0,1,2,W-1,W,W+1])
            before = model.state()
            status,result = model.apply(op,a,b,n)
            if status != 'Success':
                assert before == model.state(), (op,a,b,n,status)
            yield (scenario,step,op,a,b,n,status,result,model.state())


if __name__ == '__main__':
    for row in fixture():
        print(*row,sep='\t')
