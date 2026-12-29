"""Independent P3 scheduler/return oracle. No C# tokens, frames, page roots or layout."""
import random
from collections import Counter

SEED = 20261227
SCENARIOS = 8
ROWS = 200
CODE = 32


class Model:
    def __init__(self):
        self.current = 0
        self.active = None  # (ordinal, request)
        self.issued = 0
        self.epoch = [0,0,0]
        self.contexts = {}
        for pid in (1,2):
            self.restart(pid)

    def restart(self,pid):
        if self.current == pid:
            self.current, self.active = 0,None
        self.epoch[pid] += 1
        value = pid*100+self.epoch[pid]
        self.contexts[pid] = dict(pc=0,steps=0,budget=10,regs=[0]*9,
                                  fault=None,src=value,dst=-value)

    def state(self):
        mode = 'x' if not self.current else (1 if self.active else self.current-2)
        parts = [f'{self.current},{int(self.active is not None)},{mode},{self.issued}']
        for pid in (1,2):
            c = self.contexts[pid]
            fault = '-' if c['fault'] is None else ','.join(
                '-' if x is None else str(x) for x in c['fault'])
            regs = ','.join(map(str,c['regs']))
            parts.append(f"{c['pc']},{c['steps']},{c['budget']}:{fault}:{regs}:{c['src']},{c['dst']}")
        return '|'.join(parts)

    def protected_data(self):
        return tuple((tuple(c['regs']),c['src'],c['dst'],c['budget'],c['pc']) for c in self.contexts.values())

    @staticmethod
    def stop(c,status,continuation):
        c['fault'] = (status,c['pc'],continuation)
        return status

    def begin(self):
        if not self.current:
            return 'NoContext',None
        c = self.contexts[self.current]
        if self.active:
            return 'PrivilegeViolation',None
        if c['fault']:
            return 'ContextStopped',None
        if c['steps'] == c['budget']:
            return self.stop(c,'VmInstructionLimit',None),None
        c['steps'] += 1
        if not 0 <= c['pc'] < CODE:
            return self.stop(c,'InvalidProgramCounter',None),None
        return 'Success',c

    def apply(self,op,a,b):
        if op == 'restart':
            self.restart(a)
            return 'Success'
        if op == 'schedule':
            if self.active:
                return 'PrivilegeViolation'
            if self.contexts[a]['fault']:
                return 'ContextStopped'
            self.current = a
            return 'Success'
        if op in ('retry','continue','extend'):
            if self.active:
                return 'PrivilegeViolation'
            c = self.contexts[a]
            if op == 'extend':
                if b <= 0:
                    return 'InvalidSystemCall'
                c['budget'] += b
                return 'Success'
            if c['fault'] is None:
                return 'InvalidSystemCall'
            target = c['fault'][1 if op == 'retry' else 2]
            if target is None or not 0 <= target < CODE:
                return 'InvalidProgramCounter'
            c['pc'],c['fault'] = target,None
            return 'Success'
        if op in ('complete','deny'):
            if not self.current:
                return 'NoContext'
            c = self.contexts[self.current]
            if not self.active or self.active[0] != a:
                if self.active:
                    self.active = None
                    return self.stop(c,'PrivilegeViolation',c['pc']+1)
                if not c['fault']:
                    return self.stop(c,'PrivilegeViolation',None)
                return 'PrivilegeViolation'
            _,kind = self.active
            self.active = None
            if op == 'deny':
                return self.stop(c,'AccessDenied',c['pc']+1)
            if (kind == 0 and b != 0) or (kind != 0 and b != 2):
                return self.stop(c,'PrivilegeViolation',c['pc']+1)
            if kind == 2:
                return self.stop(c,'AccessDenied',c['pc']+1)
            if kind == 0:
                c['regs'][0] = 77
            if kind == 1:
                c['dst'] = c['src']
            c['pc'] += 1
            return 'Success'
        status,c = self.begin()
        if status != 'Success':
            return status
        if op == 'enter':
            if a not in (0,1,2):
                return self.stop(c,'InvalidSystemCall',c['pc']+1)
            if c['pc']+1 >= CODE:
                return self.stop(c,'InvalidProgramCounter',c['pc']+1)
            self.issued += 1
            self.active = (self.issued,a)
            return 'Success'
        if op == 'edit':
            return self.stop(c,'PrivilegeViolation',c['pc']+1)
        if op == 'badopcode':
            return self.stop(c,'InvalidOpcode',c['pc']+1)
        if op == 'write':
            if not 0 <= a < 9:
                return self.stop(c,'InvalidOpcode',c['pc']+1)
            c['regs'][a] = b
        if op == 'move':
            if not (0 <= a < 9 and 0 <= b < 9):
                return self.stop(c,'InvalidOpcode',c['pc']+1)
            c['regs'][b] = c['regs'][a]
        if op not in ('advance','write','move'):
            raise ValueError(op)
        c['pc'] += 1
        return 'Success'


PREFIX = [
    ('schedule',1,0),('write',3,11),('enter',0,0),('schedule',2,0),
    ('enter',0,0),('complete',1,0),('complete',1,0),('retry',1,0),
    ('schedule',2,0),('edit',0,0),('continue',2,0),('enter',2,0),
    ('complete',2,2),('retry',2,0),('enter',1,0),('complete',3,2),
    ('enter',0,0),('complete',1,0),('retry',2,0),('enter',0,0),
    ('restart',2,0),('schedule',2,0),('enter',0,0),('complete',5,0),
    ('retry',2,0),('enter',0,0),('complete',7,0),
    ('restart',1,0),('schedule',1,0),
] + [('advance',0,0)]*11 + [
    ('continue',1,0),('extend',1,5),('retry',1,0),('advance',0,0),
]


def fixture():
    rng = random.Random(SEED)
    for scenario in range(SCENARIOS):
        model = Model()
        for step in range(ROWS):
            if step < len(PREFIX):
                op,a,b = PREFIX[step]
            else:
                op = rng.choices(['restart','schedule','retry','continue','extend','advance',
                                  'write','move','enter','complete','deny','edit','badopcode'],
                                 [3,10,9,6,7,6,9,5,17,16,5,4,3])[0]
                a = b = 0
                if op in ('restart','schedule','retry','continue','extend'):
                    a,b = rng.randint(1,2),rng.choice([-1,0,2,5,10])
                elif op == 'write':
                    a,b = rng.randrange(-1,10),rng.randrange(-100,101)
                elif op == 'move':
                    a,b = rng.randrange(-1,10),rng.randrange(-1,10)
                elif op == 'enter':
                    a = rng.choice([0,0,1,2,3])
                elif op in ('complete','deny'):
                    a = rng.choice([-1,0,model.issued,max(0,model.issued-1)])
                    if model.active and rng.random() < .55:
                        a = model.active[0]
                    b = rng.choice([0,1,2])
                    if model.active and rng.random() < .6:
                        b = 0 if model.active[1] == 0 else 2
                # Bias a portion of the generated suffix toward progressing
                # the state machine, without suppressing adversarial actions.
                if rng.random() < .45:
                    if model.active:
                        op,a,b = 'complete',model.active[0],0 if model.active[1] == 0 else 2
                    elif not model.current:
                        op,a,b = 'schedule',rng.randint(1,2),0
                    else:
                        c = model.contexts[model.current]
                        if c['fault']:
                            if c['fault'][0] == 'VmInstructionLimit' and c['steps'] == c['budget']:
                                op,a,b = 'extend',model.current,5
                            elif c['pc'] >= CODE:
                                op,a,b = 'restart',model.current,0
                            else:
                                op,a,b = rng.choice(['retry','continue']),model.current,0
            before = model.protected_data()
            status = model.apply(op,a,b)
            if status != 'Success':
                assert before == model.protected_data(),(op,a,b,status)
            yield scenario,step,op,a,b,status,model.state()


if __name__ == '__main__':
    for row in fixture():
        print(*row,sep='\t')
