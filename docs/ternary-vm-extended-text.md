# Extended monitor services and text slicing

Version 2 SYS 13 dispatches on r5. Selectors are nonnegative integers of the
form family*729+operation, operation 0..728, family 0..13 reserved for this
ABI. Only selectors 730, 731 and 732 are implemented; all others trap
InvalidSystemCall. SYS 1–12 encodings are unchanged. Older v2 readers reject
SYS 13. No image layout changes.

| Selector | r0 | r2 | r4 | r3 | Result |
|---|---|---|---|---|---|
|730|text pointer|scalar start|scalar count|heap end|new string pointer|
|731|value|type tag|unused|heap end|formatted string pointer|
|732|value|type tag|unused|heap end|exact formatted string pointer|

Successful allocations return r0 pointer, r1=0 and updated r3; other registers
are preserved. The backend copies r3 into r7. Tags 1=bool, 2=trit, 3=char,
101..127=integer width, 140=bounded ti<40> bookkeeping value, 15382=F27.
Tag 140 permits only one-word values, not general 40-trit integers. String
formatting is an identity operation in compiler lowering. Buffer formatting
remains unsupported in the VM. Default formatting follows actual TIR decimal
presentation; exact formatting uses rational numerator/denominator for finite
F27, with the same special values. Formatting uses host text at the conversion
boundary; slicing uses packed trit lanes, not host Unicode text.

`string.slice(start,count)` returns a fresh immutable string, including empty
ranges. Both arguments are integer scalar positions, evaluated once in order.
Valid ranges satisfy 0<=start<=length and 0<=count<=length-start. Invalid ranges
trap IndexOutOfBounds. The new TIR `text.slice` returns string and is supported
by the interpreter and NativeAOT emitter as well as the VM. The VM validates
all source text and heap bounds before any destination write. No allocation
reclamation yet. Monitor calls count as one instruction regardless of work.
