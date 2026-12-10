# Shared instructions for coding agents

Read [VISION.md](VISION.md), [CONTRIBUTING.md](CONTRIBUTING.md), [docs/roadmap.md](docs/roadmap.md), and the selected GitHub issue before implementation. These are shared by Codex, Astra, and Copilot; chat history is not a substitute for repository contracts.

Inspect the checkout, branch, and uncommitted changes before editing. Preserve unrelated work. Follow the issue's dependencies and acceptance criteria; distinguish design proposals from implemented semantics. If contracts conflict, identify the conflict instead of inventing a language decision.

Use .NET 10 and the validation commands in CONTRIBUTING.md. Report tests and skips honestly. Native REBEL6 assembly/encoding success is not execution validation. RV32I spill slots do not imply array/buffer backend support. Never assume release dates or availability for external simulators.

Keep changes scoped, update applicable contracts and examples, and include evidence in the handoff. Do not commit, push, or post external comments unless authorized for that action.
