"""Independent integer reference and encoder; no VM imports."""
import random

WIDTH = 27
MAX = (3**WIDTH - 1)//2
SEED = 20261227

def balanced(value, width):
    out = []
    for _ in range(width):
        value, rem = divmod(value+1, 3)
        out.append("-0+"[rem])
    assert value == 0
    return "".join(reversed(out))

def number(digits):
    return sum(("-0+".index(d)-1)*3**i
               for i,d in enumerate(reversed(digits)))

def encode(op, d=0, a=0, b=0, imm=0, start=0, width=1, fn=-1):
    prefix = balanced(op-13, 3)
    reg = lambda x: balanced(x-4, 2)
    if op in (2,20):
        rest = reg(d)+balanced(imm,22)
    elif op in (3,7,11):
        rest = reg(d)+reg(a)
    elif op in (4,6,8,9,10,12):
        rest = reg(d)+reg(a)+reg(b)
    elif op == 5:
        rest = reg(d)+reg(a)+balanced(imm,20)
    elif op == 13:
        rest = balanced(fn,1)+reg(d)+reg(a)+balanced(start-13,3)+balanced(width-14,3)
    elif op == 1:
        rest = ""
    else:
        raise ValueError(op)
    return (prefix+rest).ljust(27,"0")

def trunc_div(a,b):
    return (-1 if (a<0) != (b<0) else 1)*(abs(a)//abs(b))

def evaluate(r, op, d, a, b, imm, start, width, fn):
    x, y = r[a], r[b]
    if op in (9,10) and y == 0:
        return "DivideByZero"
    if op == 20:
        if not 1 <= imm <= 27:
            return "InvalidEncoding"
        return "Success" if abs(r[d]) <= (3**imm-1)//2 else "ArithmeticOverflow"
    if op == 13:
        lo, hi = 27-start-width, 27-start
        if fn == -1:
            v = number(balanced(x,27)[lo:hi])
        else:
            if abs(x) > (3**width-1)//2:
                return "ArithmeticOverflow"
            dest = balanced(r[d],27)
            v = number(dest[:lo]+balanced(x,width)+dest[hi:])
    else:
        v = {2:lambda:imm, 3:lambda:x, 4:lambda:x+y, 5:lambda:x+imm,
             6:lambda:x-y, 7:lambda:-x, 8:lambda:x*y, 9:lambda:trunc_div(x,y),
             10:lambda:x-trunc_div(x,y)*y, 11:lambda:3*x,
             12:lambda:(x>y)-(x<y)}[op]()
    if abs(v) > MAX:
        return "ArithmeticOverflow"
    r[d] = v
    return "Success"

def rows():
    rng = random.Random(SEED)
    ops = [2,3,4,5,6,7,8,9,10,11,12,13,20]
    for epoch in range(8):
        r = [0]*9
        for i in range(200):
            op = rng.choice(ops)
            d,a,b = [rng.randrange(9) for _ in range(3)]
            start = rng.randrange(27)
            width = rng.randrange(1,28-start)
            fn = rng.choice([-1,1])
            if op == 20:
                imm = rng.randrange(0,29)
            else:
                bound = (3**(20 if op==5 else 22)-1)//2
                imm = rng.choice([0,1,-1,bound,-bound,rng.randrange(-bound,bound+1),rng.randrange(-9,10)])
            word = encode(op,d,a,b,imm,start,width,fn)
            status = evaluate(r,op,d,a,b,imm,start,width,fn)
            yield epoch,i,word,status,",".join(map(str,r))
        yield epoch,200,encode(1),"Success",",".join(map(str,r))

if __name__ == "__main__":
    for row in rows():
        print(*row, sep="\t")
