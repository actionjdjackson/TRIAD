# Working on TRIAD

This workflow applies to human contributors, Codex, Astra, and Copilot.

## Shared starting point

Read VISION.md, docs/roadmap.md, the selected GitHub issue, and the relevant language/TIR/backend contract. Inspect current source and tests before assuming that a historical issue or chat describes the checkout.

VISION.md states direction; feature documents state implemented contracts; issues track proposed work. Tests provide evidence but do not automatically settle a specification conflict. Record discrepancies in the issue and make any required semantic decision explicit. Never infer a newer language version from a commit date.

## Coordinate work

- Choose a bounded issue and check its dependencies. Record the intended scope and branch in the issue when authorized to post to GitHub.
- Use a separate branch/worktree for concurrent implementations. Do not overwrite another contributor's uncommitted work.
- Keep unrelated changes separate. Link the issue from the PR and describe the observable result.
- Update an issue when scope or a dependency changes. Do not label assembly-only evidence as executed code.
- Design issues require a concrete, recorded decision before dependent implementation. Do not expand proposals into approved features without discussion.

## Preserve semantics

Keep bool/trit and trit/ti<1> distinct, explicit conversions checked, and ternary rounding documented. Preserve lazy source branches versus eager TIR selection, defining algebra contexts, value-copy rules, and memory aliasing at the appropriate layer. Source arrays copy; TIR buffer handles may alias.

Preserve observable evaluation order, trap precedence, and execution/memory budgets. A target restriction must produce a clear diagnostic rather than silently change behavior. New instructions need validation, execution semantics, parser support where applicable, and an explicit support/rejection decision for every backend.

## Validation

From the repository root with .NET 10:

```sh
dotnet build TRIAD.slnx -c Release
dotnet test TRIAD.slnx -c Release --logger "trx;LogFileName=triad-tests.trx" --logger "html;LogFileName=triad-tests.html"
```

For RV32I-to-REBEL6 differential execution, set TRIAD_R2R_SIMULATOR to a compatible local RV32IToREBEL executable before running tests. See docs/rv32-stack-spilling.md and docs/rebel6-compat-phase3.md. Missing-tool skips are not passes.

Use the applicable scripts in tools/backend and their documented target requirements. Keep dependencies pinned. Report exact commands, revisions, failures, and skips. Never commit machine-specific paths, credentials, generated binaries, or ignored test output merely to make a report reproducible.

Test valid behavior, invalid input, bounds, traps, and relevant loops/merges. For backend changes compare result/status with the interpreter and check observable effects where applicable. Timing or register-flip statistics do not establish energy savings.

## Definition of done

- The issue's acceptance criteria and dependencies are satisfied.
- Relevant regression checks pass; unsupported or untested paths are stated explicitly.
- Documentation, runnable examples where useful, and target support statements match the code.
- The PR explains the problem, resulting behavior, validation, and remaining limits.
- Review evidence is linked before closing the issue. Only say work is committed, pushed, or published when that action actually succeeded.
