; Centered low and high fields. Result is -2; eight instructions including HALT.
LI r1, 4
LI r2, -2
LI r0, 0
TINSERT r0, r1, 0, 8
TINSERT r0, r2, 8, 19
TEXTRACT r3, r0, 0, 8
TEXTRACT r0, r0, 8, 19
HALT
