import json
import sys
from contracts import construct, execute, InputError, ArithmeticOverflow

contract, mode, a, b = sys.argv[1:]
trace = []
status, stage, value, diagnostic = 'ok', 'execution', None, None
try:
    inputs = construct(contract, int(a), int(b))
except InputError as e:
    status, stage, diagnostic = 'reject-input', 'construction', str(e)
else:
    try:
        value = execute(contract, mode, *inputs, lambda x: trace.append(str(x)))
    except ArithmeticOverflow as e:
        status, diagnostic = 'overflow', str(e)
print(json.dumps(dict(status=status, stage=stage, value=value, trace=trace, diagnostic=diagnostic)))
