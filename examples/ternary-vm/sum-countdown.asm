; Sum the integers from 1 through 3, then halt with the result in r0.
LI r0, 3
LI r1, 0

loop:
ADD r1, r1, r0
ADDI r0, r0, -1
BRP r0, loop

MOV r0, r1
HALT
