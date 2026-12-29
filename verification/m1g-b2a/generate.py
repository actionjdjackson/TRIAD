"""Independent standard-library scalar word/operation oracle for M1 FLOAT."""
from fractions import Fraction as F
from functools import lru_cache
from random import Random

MAX = (3**27-1)//2
SEED = 20261227
NAN, POS, NEG = "nan", "+inf", "-inf"

class Format:
    def __init__(self, p, e):
        self.p, self.e = p, e
        self.radix = 3**p
        self.unit = 3**(p-1)
        self.h = (self.radix-1)//2
        self.l = (self.unit+1)//2
        self.emin = -(3**e-1)//2
        self.emax = -self.emin-1
        self.last = self.h+(self.emax-self.emin)*self.unit

    def pack(self, m, e):
        return e*self.radix+m

    def decode(self, raw):
        e, m = divmod(raw+self.h, self.radix)
        m -= self.h
        if e == self.emax+1:
            return {0:NAN,self.h:POS,-self.h:NEG}.get(m)
        if not self.emin <= e <= self.emax or (e != self.emin and abs(m)<self.l):
            return None
        return m, e

    def exact(self, pair):
        if isinstance(pair, str):
            return pair
        m, e = pair
        return m*F(3)**(e-self.p+1)

    @lru_cache(maxsize=4096)
    def rank(self, r):
        if r <= self.h:
            return r,self.emin
        page, digit = divmod(r-self.h-1,self.unit)
        return self.l+digit,self.emin+1+page

    @lru_cache(maxsize=4096)
    def value(self, r):
        return self.exact(self.rank(r))

    def round(self, x, mode):
        if isinstance(x,str):
            return self.pack({NAN:0,POS:self.h,NEG:-self.h}[x], self.emax+1)
        # Binary search exact ordered positive ranks, including the hypothetical
        # next value at overflow, instead of the production exponent algorithm.
        mag=abs(x)
        low,high=0,self.last+1
        while high-low>1:
            mid=(low+high)//2
            if self.value(mid)<=mag:
                low=mid
            else:
                high=mid
        side=2*mag-self.value(low)-self.value(high)
        r=high if side>0 or (side==0 and mode==0 and low%2) else low
        if r>self.last:
            return self.round(NEG if x<0 else POS,mode)
        m,e=self.rank(r)
        return self.pack(-m if x<0 else m,e)

FORMATS=[Format(21,6),Format(18,9)]

def neg(x):
    return {NAN:NAN,POS:NEG,NEG:POS}[x] if isinstance(x,str) else -x

def sign(x):
    return -1 if x==NEG or (not isinstance(x,str) and x<0) else 1

def inf(s):
    return POS if s>0 else NEG

def arithmetic(fn,a,b):
    if NAN in (a,b):
        return NAN
    if fn==2:
        b=neg(b)
        fn=1
    ai,bi=isinstance(a,str),isinstance(b,str)
    if fn==1:
        if ai and bi: return a if a==b else NAN
        if ai: return a
        if bi: return b
        return a+b
    if fn==3:
        if ai or bi:
            return NAN if a==0 or b==0 else inf(sign(a)*sign(b))
        return a*b
    if (a==0 and b==0) or (ai and bi): return NAN
    if b==0: return inf(sign(a))
    if ai: return inf(sign(a)*sign(b))
    if bi: return F(0)
    return a/b

def comparison(a,b):
    if NAN in (a,b): return None
    if a==b: return 0
    if a==NEG or b==POS: return -1
    if a==POS or b==NEG: return 1
    return (a>b)-(a<b)

def evaluate(fmt,fn,mode,rawa,rawb):
    f=FORMATS[fmt]
    if fn==8:
        return "Success",f.round(F(rawa),mode)
    source=FORMATS[1-fmt] if fn==11 else f
    pair=source.decode(rawa)
    if pair is None: return "InvalidFloatEncoding",37
    a=source.exact(pair)
    if fn==10: return "Success",37
    if fn==11: return "Success",f.round(a,mode)
    if fn==5: return "Success",f.round(neg(a),mode)
    if fn==9:
        if isinstance(a,str): return "InvalidFloatConversion",37
        integer=int(a)
        return ("Success",integer) if abs(integer)<=MAX else ("ArithmeticOverflow",37)
    if fn==7:
        normal=not isinstance(pair,str) and abs(pair[0])>=f.l
        subnormal=not isinstance(pair,str) and 0<abs(pair[0])<f.l
        return "Success",int([a==NAN,a in (POS,NEG),not isinstance(a,str),a==0,normal,subnormal][mode])
    other=f.decode(rawb)
    if other is None: return "InvalidFloatEncoding",37
    b=f.exact(other)
    if fn==6:
        c=comparison(a,b)
        return "Success",int([c==0,c!=0,c==-1,c in (-1,0),c==1,c in (0,1),c is not None,c is None][mode])
    return "Success",f.round(arithmetic(fn,a,b),mode)

def values(f):
    return [f.pack(0,f.emin), f.pack(1,f.emin), f.pack(f.unit,0),
            f.pack(-f.unit,-1), f.round(POS,0), f.round(NEG,0), f.round(NAN,0)]

def rows():
    rng=Random(SEED)
    for i,f in enumerate(FORMATS):
        v=values(f)
        edge=[f.pack(f.l-1,f.emin),f.pack(f.l,f.emin),
              f.pack(f.h,f.emax),f.pack(-f.h,f.emax),
              f.pack(f.h,0),f.pack(f.l,1),f.pack(3,f.emin),f.pack(2*f.unit//3,1)]
        pairs=[(a,b) for a in v for b in v]
        pairs += [(edge[a],edge[b]) for a,b in ((0,6),(1,0),(2,2),(2,3),(3,2),(2,6),(6,7),(4,5))]
        pairs += [(f.pack(rng.choice([-1,1])*rng.randint(f.l,f.h),rng.randint(-40,40)),
                   f.pack(rng.choice([-1,1])*rng.randint(f.l,f.h),rng.randint(-40,40))) for _ in range(12)]
        def row(fn,mode,a,b=0):
            status,result=evaluate(i,fn,mode,a,b)
            return i,fn,mode,a,b,status,result
        for a,b in pairs:
            for fn in range(1,5):
                for mode in range(2):
                    yield row(fn,mode,a,b)
        for a in v+edge:
            for fn in (5,9,10):
                yield row(fn,0,a)
            for mode in range(6):
                yield row(7,mode,a)
        for a in v:
            for b in v:
                for mode in range(8):
                    yield row(6,mode,a,b)
        for mode in range(2):
            for a in (0,1,-1,MAX,-MAX,3**21,3**18,-3**18,123456789):
                yield row(8,mode,a)
            for a in values(FORMATS[1-i])+[FORMATS[1-i].pack(FORMATS[1-i].h,FORMATS[1-i].emax)]:
                yield row(11,mode,a)
        invalid=[0,f.pack(1,0),f.pack(1,f.emax+1)]
        for a in invalid:
            for fn in (1,5,6,7,9,10):
                yield row(fn,0,a,v[2])
            yield row(1,0,v[2],a)
        yield row(11,0,0)

if __name__=="__main__":
    for row in rows():
        print(*row,sep="\t")
