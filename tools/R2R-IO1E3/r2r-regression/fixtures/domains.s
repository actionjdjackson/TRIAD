.text
.align 6
.globl main
main:
    li t3, 2
    bne a4, t3, entry_count
    li t3, -1
    blt a0, t3, entry_range
    li t3, 1
    blt t3, a0, entry_range
    blt a1, zero, entry_range
    blt t3, a1, entry_range
    mv a4, a0
    li a1, 0
    j verify
entry_count:
    li a1, 15
    li a4, 0
    j verify
entry_range:
    li a1, 14
    li a4, 0
    j verify
verify:
    mv gp, a1
    mv a1, a4
    li a0, 0
    ecall
    jalr zero, 0(ra)
.data
