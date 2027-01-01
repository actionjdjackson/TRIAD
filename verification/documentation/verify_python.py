"""Verify comment-only changes to listed Python research helpers."""

import argparse
import ast
import io
import json
from pathlib import Path
import tokenize


# Tokenize source bytes using Python's encoding rules. Return two ordered
# lists: executable tokens (including indentation) and original comment text.
def streams(source):
    tokens = list(tokenize.tokenize(io.BytesIO(source).readline))
    return (
        [(t.type, t.string) for t in tokens if t.type not in (tokenize.COMMENT, tokenize.NL)],
        [t.string for t in tokens if t.type == tokenize.COMMENT],
    )


# Compare source bytes before and after: require equal ASTs and meaningful
# tokens, preserve the old comment sequence, and require explanatory comments
# on every explicit function and class (including nested declarations).
# Return the declaration and added-comment counts, or raise on a discrepancy.
def verify(before, after, name):
    old_tree = ast.parse(before, filename=name)
    new_tree = ast.parse(after, filename=name)
    if ast.dump(old_tree, include_attributes=False) != ast.dump(new_tree, include_attributes=False):
        raise ValueError(f"{name}: AST changed")
    old_tokens, old_comments = streams(before)
    new_tokens, new_comments = streams(after)
    if old_tokens != new_tokens:
        raise ValueError(f"{name}: executable tokens changed")
    remaining = iter(new_comments)
    for comment in old_comments:
        if not any(comment == candidate for candidate in remaining):
            raise ValueError(f"{name}: original comment removed or reordered: {comment}")
    encoding, _ = tokenize.detect_encoding(io.BytesIO(after).readline)
    lines = after.decode(encoding).splitlines()
    declarations = [n for n in ast.walk(new_tree)
                    if isinstance(n, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef))]
    for n in declarations:
        start = min([n.lineno] + [d.lineno for d in n.decorator_list])
        preceding = lines[start - 2] if start > 1 else ""
        if (not ast.get_docstring(n) and
                not preceding.lstrip().startswith("# ")):
            raise ValueError(f"{name}:{start}: undocumented {n.name}")
    compile(new_tree, name, "exec")
    return {"path": name, "declarations": len(declarations),
            "added_comment_lines": len(new_comments) - len(old_comments)}


# Parse baseline, patched checkout, scope list and report paths. Audit every
# listed file and write a new JSON report only after all checks pass.
def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("patched", type=Path)
    parser.add_argument("scope", type=Path)
    parser.add_argument("report", type=Path)
    args = parser.parse_args()
    names = [line.strip() for line in args.scope.read_text().splitlines() if line.strip()]
    if not names or len(set(names)) != len(names):
        raise ValueError("Empty or duplicate scope")
    files = [verify((args.baseline / name).read_bytes(),
                    (args.patched / name).read_bytes(), name) for name in names]
    report = {"files": files, "file_count": len(files),
              "declarations": sum(f["declarations"] for f in files),
              "added_comment_lines": sum(f["added_comment_lines"] for f in files)}
    with args.report.open("x", encoding="utf-8") as stream:
        json.dump(report, stream, indent=2)
        stream.write("\n")
    print(f"PASS: {report['file_count']} Python files, {report['declarations']} declarations")


if __name__ == "__main__":
    main()
