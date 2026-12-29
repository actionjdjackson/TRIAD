"""Independent paged ownership reference.

Objects own dense *relative* scalar values, roots and edges determine
ownership by recomputation, and page occupancy/residency are separate
sets derived from live extents. No C# handle, frame, or page-table code.
"""
from collections import Counter
from dataclasses import dataclass, field
from random import Random

W = 729
TOP = W**3
CAPACITY = 4
SEED = 20261228
SCENARIOS = 8
STEPS = 220
NULL = (0,False,0)
MAX_WORD = (3**27-1)//2


@dataclass
class Object:
    base: int
    slot: int
    word: int
    child: int = 0
    data: list = field(default_factory=lambda:[0,0])


def pages(base):
    return set(range(base//W,(base+2)//W+1))


class Model:
    def __init__(self):
        self.objects = {}
        self.refs = [NULL]
        self.pins = [0]
        self.resident = set()
        self.generations = Counter()
        self.serial = 0
        self.reclaimed = 0
        self.failure = None

    def counts(self):
        return Counter([o for o,own,_ in self.refs if o and own] +
                       [o.child for o in self.objects.values() if o.child])

    def occupied(self):
        return {p for o in self.objects.values() for p in pages(o.base)}

    def resolve(self,i):
        oid = self.refs[i][0]
        obj = self.objects.get(oid)
        return oid if obj and obj.slot else 0

    def sweep(self):
        while True:
            counts = self.counts()
            dead = []
            for oid,o in self.objects.items():
                if counts[oid] == 0:
                    o.slot = 0
                    if oid not in self.pins:
                        dead.append(oid)
            if not dead:
                break
            for oid in dead:
                del self.objects[oid]
                self.reclaimed += 1
        self.resident &= self.occupied()

    def overlaps(self,base,except_id=0):
        return any(oid != except_id and base < o.base+3 and o.base < base+3
                   for oid,o in self.objects.items())

    def rent(self,needed):
        needed = needed-self.resident
        if self.failure is not None:
            if len(needed)>self.failure:
                self.failure=None
                return False
            self.failure-=len(needed)
        self.resident |= needed
        return True

    def reaches(self,start,target):
        while start:
            if start == target:
                return True
            start = self.objects[start].child
        return False

    def state(self):
        counts = self.counts()
        occupied = self.occupied()
        ledger = [len(occupied),len(self.resident),len({p//W for p in occupied}),
                  sum(bool(o.slot) for o in self.objects.values()),sum(counts.values()),
                  len(self.objects),len(self.objects)*3,sum(bool(p) for p in self.pins),
                  self.reclaimed,sum(bool(v) for o in self.objects.values() for v in o.data),
                  sum(bool(o.child) for o in self.objects.values())]
        entries = []
        for oid,o in sorted(self.objects.items(),key=lambda item:item[1].base):
            entries.append(':'.join(map(str,[o.base,o.word if o.slot else 0,counts[oid],
                self.pins.count(oid),self.objects[o.child].word if o.child else 0,*o.data])))
        return ','.join(map(str,ledger))+'|'+','.join(f'{p}:{int(p in self.resident)}' for p in sorted(occupied))+'|'+ ';'.join(entries)

    def perform(self,op,a,b,c):
        status = 'Success'
        result = NULL
        value = 0
        oid = self.resolve(a) if op not in ('alloc','fail','unpin','pload','pread','pwrite') else 0
        obj = self.objects.get(oid)
        if op == 'fail':
            self.failure=a
        elif op == 'alloc':
            if self.overlaps(a) or len(self.occupied()|pages(a))>CAPACITY:
                status='MemoryLimitExceeded'
            else:
                used={o.slot for o in self.objects.values()}
                slot=next(s for s in range(1,len(used)+2) if s not in used)
                self.generations[slot]+=1
                self.serial+=1
                word=slot+531441*self.generations[slot]
                self.objects[self.serial]=Object(a,slot,word)
                result=(self.serial,True,word)
        elif op == 'unpin':
            if self.pins[a]:
                self.pins[a]=0
                self.sweep()
            else:
                status='InvalidHandle'
        elif op in ('pload','pread','pwrite'):
            obj=self.objects.get(self.pins[a])
            status,result,value=self.access(op[1:],obj,b,c)
        elif not oid:
            status='InvalidHandle'
        elif op == 'release':
            if not self.refs[a][1]:
                status='OwnershipViolation'
            else:
                self.refs[a]=NULL
                self.sweep()
        elif op == 'pin':
            value=1
        elif op in ('borrow','retain'):
            result=(oid,op=='retain',obj.word)
        elif op == 'store':
            child=self.resolve(b)
            if not child and self.refs[b]!=NULL:
                status='InvalidHandle'
            elif self.reaches(child,oid):
                status='OwnershipViolation'
            else:
                obj.child=child
                self.sweep()
        elif op == 'move':
            if oid in self.pins:
                status='ObjectBusy'
            elif self.overlaps(b,oid) or len(self.occupied()|pages(b))>CAPACITY:
                status='MemoryLimitExceeded'
            elif b != obj.base:
                needed={(b+i+1)//W for i,v in enumerate(obj.data) if v}
                if not self.rent(needed):
                    status='MemoryLimitExceeded'
                else:
                    obj.base=b
                    self.resident &= self.occupied()
        elif op in ('read','write','load'):
            status,result,value=self.access(op,obj,b,c)
        else:
            raise AssertionError(op)
        if op in ('alloc','borrow','retain','load','pload'):
            self.refs.append(result)
            value=result[2]
        if op=='pin':
            self.pins.append(oid if status=='Success' else 0)
        return status,value

    def access(self,op,obj,offset,value):
        if obj is None:
            return 'InvalidHandle',NULL,0
        if not 0<=offset<3:
            return 'ObjectBounds',NULL,0
        if op=='load':
            if offset!=0:
                return 'OwnershipViolation',NULL,0
            child=obj.child
            return 'Success',(child,False,self.objects[child].word) if child else NULL,0
        if offset==0:
            return 'OwnershipViolation',NULL,0
        if op=='write':
            if not self.rent({(obj.base+offset)//W}):
                return 'MemoryLimitExceeded',NULL,0
            obj.data[offset-1]=value
            return 'Success',NULL,0
        return 'Success',NULL,obj.data[offset-1]


def rows():
    rng=Random(SEED)
    # Two nonzero scalar words on different pages; staged move fails after one
    # frame then succeeds. Parent survives via pin and keeps its child alive.
    prefix=[
        ('alloc',W-2,0,0),('alloc',0,0,0),('store',1,2,0),
        ('write',1,1,19),('write',1,2,-37),('fail',1,0,0),
        ('move',1,3*W-2,0),('move',1,3*W-2,0),
        ('pin',1,0,0),('release',2,0,0),('release',1,0,0),
        ('pload',1,0,0),('unpin',1,0,0),('read',3,1,0),
        ('alloc',3*W-2,0,0),('read',4,1,0),
    ]
    bases=[0,3,6,W-2,W,W+3,2*W-2,2*W,3*W-2,3*W,728*W,729*W-2,729*W,TOP-3]
    for scenario in range(SCENARIOS):
        m=Model()
        for step in range(STEPS):
            if step<len(prefix):
                op,a,b,c=prefix[step]
            else:
                op=rng.choice(['alloc']*4+['release','pin','unpin','borrow','retain','store','load','move','write','read','pread','pwrite','pload']*2+['fail'])
                good=[i for i in range(len(m.refs)) if m.resolve(i)]
                roots=[i for i in good if m.refs[i][1]]
                pins=[i for i,p in enumerate(m.pins) if p]
                def pick(valid,n):
                    return rng.choice(valid) if valid and rng.random()<.85 else rng.randrange(n)
                a=pick(roots if op=='release' else good,len(m.refs))
                b=rng.choice([0,1,1,2,2,3,-1])
                c=rng.choice([0,1,-1,173,MAX_WORD,-MAX_WORD])
                if op=='alloc':
                    a=rng.choice(bases)
                elif op=='move':
                    b=rng.choice(bases)
                elif op=='store':
                    b=pick([0]+good,len(m.refs))
                elif op in ('unpin','pload','pread','pwrite'):
                    a=pick(pins,len(m.pins))
                elif op=='fail':
                    a=rng.randrange(3)
            before=m.state()
            status,value=m.perform(op,a,b,c)
            after=m.state()
            if status!='Success':
                assert before==after,(scenario,step,op,status)
            yield scenario,step,op,a,b,c,status,value,after


if __name__=='__main__':
    for row in rows():
        print(*row,sep='\t')
