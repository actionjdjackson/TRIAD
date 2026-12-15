.text
.align 6
.globl main
main:
    li a1, 42
    li gp, 0
    li a0, 0
    ecall
    jalr zero, 0(ra)
.data
