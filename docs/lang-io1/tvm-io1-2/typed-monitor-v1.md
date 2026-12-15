# TVM-IO1/IO2: typed scalar monitor v1

Status: implementation candidate; requires local .NET compilation and tests.

`--monitor-entry` retains the IO1E4 experimental four-argument ti<1..12>/bool/trit profile and original encoding. `--typed-entry` is mutually exclusive and opts into typed scalar monitor v1. It allows `ti<1..27>`, `trit`, `bool`, and `tf<21,6>` as entry parameters. No fixed four-argument limit; the existing code/spill-frame/RAM limits still apply. Text, arrays, wider integers and other float formats (including the language default `float`, tf<18,9>) remain explicitly rejected for entry parameters.

## Invocation

Compile once, run with a count followed by one token per line. `run image.tvm -- arg ...` constructs the count and line stream automatically, replacing stdin for that invocation. It is transport sugar and does not identify or authenticate an image's entry profile. It also works with the historical integer monitor profile if passed its numeric tokens. For the typed profile, Boolean tokens must be exactly `true`/`false`. Integer and trit tokens use ASCII decimal digits with optional sign. Floats use fixed-point decimal with optional sign and point, or exactly `nan`, `+inf`, `-inf`. Scientific notation and whitespace are not accepted. Empty input or missing tokens reject. LF and CRLF are supported; a final line need not end in a newline. CLI argument tokens cannot contain line separators CR/LF. Additional stdin lines after the declared arguments remain available to the guest; the protocol does not promise EOF after arguments.

The VM core has no dependency on TIR. Shared finite decimal conversion uses `FloatEntryConversion.FromRational`, extracted from the logical IO1D implementation without changing its numerical policy. Round once to nearest, ties to even rank, reject finite magnitude beyond the largest finite value, preserve gradual underflow and canonical zero. Pack the exact exponent and significand into the existing F27 word (6 exponent + 21 significand trits), validate using the existing codec. No binary floating-point intermediates.

## Extended monitor service

Uses existing version-2 image encoding and `SYS 13`, family 4 operation 1 (selector 2917 in r5). This is a new service capability, not a new instruction encoding. Older VMs that lack this selector cannot execute the typed profile; the image version alone does not advertise the new service. Type tag in r2: 1 bool, 2 trit, 101..127 integer widths 1..27, 15382 F27. The count uses tag 127. On success r0 contains the canonical word and r1=0; on failure r0 unchanged and r1=1 parse, 2 range, 3 limit. Unsupported tag traps InvalidSystemCall. I/O errors trap MonitorIoError. Typed reads bound the token to 32768 characters before constructing the string. On limit failure the stream is not drained; the compiler prologue exits. Argument status codes: 14 range, 15 count, 16 parse, 17 limit. CLI returns 1 for nonzero guest exit or trap, 2 for host usage errors. All declared input values are validated before any user TIR instruction or output. Input preparation consumes VM steps but not the TIR instruction budget. No user code is run by the transport. No program image is rewritten between invocations.

## Verification

Run `dotnet test tests/TernaryVm.Tests --filter FullyQualifiedName~TypedEntryTests`, then `dotnet test`, `dotnet build src/TRIAD.Cli -c Release`, `python3 -B tests/cli/verify_io1d.py`. Run original `tests/cli/verify_io1e.py --arm64 --out TestResults/tvm-io1-2-legacy-r1` after Release builds to confirm historical monitor behavior. Preserve historical evidence rather than overwriting existing result directories. See package README for command examples.

Future: typed Unicode scalar and UTF-9T heap loading, typed array descriptors and ownership, other F27 formats with explicit format semantics. Those are not implemented by this patch.
