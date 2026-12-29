"""Independent flat-page oracle, dense word arrays, two private contexts.

No implementation-code imports, two-level tables or frame pool. Entire
source values are copied by slicing and a transaction is published only
after independent per-word rights and provider-failure checks.
"""
from collections import Counter
from random import Random

W = 729
TOP = W**3
PAGES = [0,1,2,728,729,730, W*W-1]
LIMIT = 6
SEED = 20261227
SCENARIOS = 8
STEPS = 200
MAX_WORD = (3**27-1)//2


class Model:
    def __init__(self):
        self.pages = [{},{}]
        self.extents = [{},{}]
        self.receipts = [None]
        self.fail_after = None

    def committed(self):
        return sum(map(len,self.pages))

    def resident(self):
        return sum(p[2] is not None for ctx in self.pages for p in ctx.values())

    def state(self):
        states = [f'{self.committed()},{self.resident()}']
        for ctx in range(2):
            pages = self.pages[ctx]
            header = [len(pages),sum(p[2] is not None for p in pages.values()),
                      len({p//W for p in pages}),len(self.extents[ctx])]
            entries = []
            for p,(rights,managed,words) in sorted(pages.items()):
                payload = ','.join(f'{i}={v}' for i,v in enumerate(words or []) if v)
                entries.append(f'{p}:{rights}:{int(managed)}:{int(words is not None)}:{payload}')
            states.append(','.join(map(str,header))+'|'+ ';'.join(entries))
        return '|'.join(states)

    def authorized(self,ctx,start,n,write):
        if start < 0 or start > TOP or n < 0 or n > TOP-start:
            return 'MemoryBounds'
        # Deliberately inspect individual words instead of page spans.
        for addr in range(start,start+n):
            page = self.pages[ctx].get(addr//W)
            if page is None:
                return 'UnmappedAddress'
            rights,managed,_ = page
            if managed or rights < int(write):
                return 'AccessDenied'
        return 'Success'

    def value(self,ctx,address):
        data = self.pages[ctx][address//W][2]
        return data[address%W] if data is not None else 0

    def materialize(self,ctx,addresses):
        missing = sorted({a//W for a in addresses if self.pages[ctx][a//W][2] is None})
        # A denied batch does not change the model frames; consumed fault
        # injection state is an observation, not part of architectural state.
        if self.fail_after is not None:
            if self.fail_after < len(missing):
                self.fail_after = None
                return False
            self.fail_after -= len(missing)
        for p in missing:
            self.pages[ctx][p][2] = [0]*W
        return True

    def perform(self,ctx,op,a,b,c,d):
        pages = self.pages[ctx]
        status = 'Success'
        result = 0
        if op == 'map':
            receipt = None
            if b <= 0 or c not in (-1,0,1):
                status = 'InvalidSystemCall'
            elif a < 0 or a >= TOP or a % W or b > (TOP-a)//W:
                status = 'MemoryBounds'
            elif any(p in pages for p in range(a//W,a//W+b)):
                status = 'ObjectBusy'
            elif self.committed()+b > LIMIT:
                status = 'MemoryLimitExceeded'
            else:
                receipt = len(self.receipts)
                self.extents[ctx][receipt] = (a//W,b,c,d)
                for p in range(a//W,a//W+b):
                    pages[p] = [c,d,None]
                result = 1
            self.receipts.append(receipt)
        elif op == 'release':
            if self.receipts[a] not in self.extents[ctx]:
                status = 'InvalidHandle'
            else:
                p,n,_,managed = self.extents[ctx][self.receipts[a]]
                if managed:
                    status = 'AccessDenied'
                else:
                    for page in range(p,p+n):
                        del pages[page]
                    del self.extents[ctx][self.receipts[a]]
        elif op == 'fail':
            self.fail_after = a
        elif op in ('read','write'):
            status = self.authorized(ctx,a,1,op=='write')
            if status == 'Success':
                if op == 'read':
                    result = self.value(ctx,a)
                elif not self.materialize(ctx,[a]):
                    status = 'MemoryLimitExceeded'
                else:
                    pages[a//W][2][a%W] = b
        elif op == 'copy':
            assert c > 0
            status = self.authorized(ctx,a,c,False)
            if status == 'Success':
                status = self.authorized(ctx,b,c,True)
            if status == 'Success':
                values = [self.value(ctx,x) for x in range(a,a+c)]
                if not self.materialize(ctx,range(b,b+c)):
                    status = 'MemoryLimitExceeded'
                else:
                    for x,v in enumerate(values,b):
                        pages[x//W][2][x%W] = v
        else:
            raise AssertionError(op)
        return status,result


def rows():
    rng = Random(SEED)
    # Deterministic prefix: global isolation, boundary copy, late denial,
    # staged last-page failure, scrubbed reuse and same numeric addresses.
    prefix = [
        (0,'map',728*W,2,1,0),(0,'map',0,2,1,0),(1,'map',0,1,1,0),
        (0,'write',729*W-1,17,0,0),(0,'write',729*W,-91,0,0),
        (1,'read',0,0,0,0),(0,'fail',1,0,0,0),
        (0,'copy',729*W-1,W-1,2,0),(0,'copy',729*W-1,W-1,2,0),
        (1,'map',W,1,0,0),(1,'copy',0,W-1,2,0),
        (0,'release',2,0,0,0),(1,'release',2,0,0,0),
        (0,'map',0,2,1,0),(0,'read',W-1,0,0,0),
        (0,'write',0,0,0,0),
    ]
    for scenario in range(SCENARIOS):
        model = Model()
        for step in range(STEPS):
            if step < len(prefix):
                ctx,op,a,b,c,d = prefix[step]
            else:
                ctx = rng.randrange(2)
                op = rng.choice(['map']*5+['release']*3+['read','write','copy']*4+['fail'])
                def address():
                    good = list(model.pages[ctx])
                    p = rng.choice(good) if good and rng.random()<.75 else rng.choice(PAGES)
                    return p*W+rng.choice([0,1,2,W-2,W-1])
                a,b,c,d = address(),0,0,0
                if op == 'map':
                    p = rng.choice(PAGES)
                    a = p*W
                    b = 2 if p+1 in PAGES and rng.random()<.3 else 1
                    c = rng.choice([-1,0,1,1,1])
                    d = int(rng.random()<.2)
                    if rng.random()<.1:
                        a += 1
                elif op == 'release':
                    good = list(model.extents[ctx])
                    a = rng.choice(good) if good and rng.random()<.8 else rng.randrange(len(model.receipts))
                elif op == 'write':
                    b = rng.choice([0,1,-1,MAX_WORD,-MAX_WORD,173])
                elif op == 'copy':
                    b = address()
                    c = rng.choice([1,2,3,10,W+1])
                elif op == 'fail':
                    a = rng.randrange(3)
            before = model.state()
            status,result = model.perform(ctx,op,a,b,c,d)
            after = model.state()
            if status != 'Success':
                assert before == after, (scenario,step,op,status)
            yield scenario,step,ctx,op,a,b,c,d,status,result,after


if __name__ == '__main__':
    for row in rows():
        print(*row,sep='\t')
