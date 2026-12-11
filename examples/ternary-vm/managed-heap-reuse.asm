; Explicit reclamation stress benchmark. No automatic compiler lifetime analysis.
ADJSP -16
LI r0, 4080
LI r5, 2194
SYS 13
LI r8, 10000
loop:
LI r0, 32
LI r5, 2188
SYS 13
ST r8, r0, 0
LI r5, 2190
SYS 13
ADDI r8, r8, -1
BRP r8, loop
LI r5, 2193
SYS 13
LI r0, 9
LI r5, 2192
SYS 13
ADJSP 16
HALT
