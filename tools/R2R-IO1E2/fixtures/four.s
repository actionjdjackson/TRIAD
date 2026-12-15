.text
.align 6
.globl main
main:
    li t3, 4
    bne a4, t3, entry_count
    li t3, -265720
    blt a0, t3, entry_range
    blt a1, t3, entry_range
    blt a2, t3, entry_range
    blt a3, t3, entry_range
    li t3, 265720
    blt t3, a0, entry_range
    blt t3, a1, entry_range
    blt t3, a2, entry_range
    blt t3, a3, entry_range
    sub t0, a0, a1
    li t3, -265720
    blt t0, t3, overflow
    li t3, 265720
    blt t3, t0, overflow
    sub t1, a2, a3
    li t3, -265720
    blt t1, t3, overflow
    li t3, 265720
    blt t3, t1, overflow
    add t0, t0, t1
    li t3, -265720
    blt t0, t3, overflow
    li t3, 265720
    blt t3, t0, overflow
    mv a4, t0
    li a1, 0
    j verify
overflow:
    li a1, 1
    li a4, 0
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
