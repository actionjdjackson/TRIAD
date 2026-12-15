# LANG-IO1A v0.2 — scope amendment

This is a complete amended design and acceptance-test inventory, superseding v0.1 while retaining the original documents. It includes trit, bool, ti<N>, tf<P,E>, float alias, char, string, and one-dimensional arrays of these types. No implementation or benchmark evidence has changed. The frozen TB4R2C charter remains binding.

Install on `feature/lang-io1` (create only if not already present). From repository root:

```bash
unzip -n ~/Downloads/TRIAD-LANG-IO1A-v0.2.zip -d /tmp
mkdir -p docs/lang-io1/v0.2
cp -n /tmp/LANG-IO1A-v0.2/*.md docs/lang-io1/v0.2/
git add docs/lang-io1/v0.2/
git diff --cached --check
git commit -m "Amend LANG-IO1 design for text and one-dimensional arrays"
```

Review the proposed limits, exact JSON transport grammar, array input copy semantics, and finite-float input policy before implementation. Begin IO1B1 against the current committed source, then IO1B2. No code patch is included.
