# M1C-C1: Physical frame pool

Experimental host-managed mechanism, not executable v5 support. Following the mechanism/policy separation in OSTEP, the pool does not select victims, swap, or manage logical mappings.

Hypothesis: lazy host backing reserves payload slots proportional to allocated frames, not logical capacity. Predicted payload slots: 729 × allocated frames; maximum 531441. These are modeled word slots, not host bytes or native hardware measurements.

The pool assigns the lowest available physical frame ID (0–728), returns false and -1 on exhaustion, and initializes every word to immutable 27-trit zero before publishing a frame. Release drops the backing array. Reallocation creates fresh zeroed backing. Reads and writes require an allocated frame and valid offset; writes require a 27-trit word. Invalid operations do not modify payload or accounting.

Frame IDs are privileged reusable indices, not generation-protected guest references. The future integration layer must detach mappings before releasing frames and prevent stale or duplicate ownership. No concurrent access is supported. The host array scan is linear in installed frame count; no native performance claim is made. Host object overhead and garbage collection are excluded from ResidentWords. Legacy execution and v5 execution gating are unchanged.
