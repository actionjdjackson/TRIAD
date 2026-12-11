; F27 assembly selects TRIADVM 2 automatically.
FLI r1, 1, EvenRank
FLI r2, 3, EvenRank
FDIV r3, r1, r2, EvenRank
FADD r0, r3, r3, EvenRank
FADD r0, r0, r3, EvenRank
FCHK r0
; The existing monitor reports integer r0: explicitly convert the exact result.
FTOI r0, r0
HALT
