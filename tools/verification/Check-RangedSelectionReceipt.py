"""Fail-closed inventory and exact-source receipt for the RangedActionSelectionCheck gate."""
import argparse
import hashlib
import json
from collections import Counter
from pathlib import Path
import re
import sys


class ReceiptError(Exception):
    pass


def sha(data):
    return hashlib.sha256(data).hexdigest()


def normalized_source_digest(path):
    source = path.read_bytes().decode("utf-8-sig").replace("\r\n", "\n")
    return sha(source.encode("utf-8"))


def inventory(name, expected, observed):
    if not isinstance(expected, list) or not expected or any(not isinstance(x, str) or not x for x in expected):
        raise ReceiptError(f"Invalid required {name} inventory")
    if len(set(expected)) != len(expected):
        raise ReceiptError(f"Duplicate required {name}")
    counts = Counter(observed)
    missing = sorted(set(expected) - counts.keys())
    extra = sorted(counts.keys() - set(expected))
    duplicate = sorted(k for k, v in counts.items() if v != 1)
    if missing or extra or duplicate:
        raise ReceiptError(f"{name} inventory mismatch: missing={missing}, extra={extra}, duplicates={duplicate}")


def validate(lines, manifest, root):
    if manifest.get("schema") != 1:
        raise ReceiptError("Unsupported required receipt schema")
    expected_cases = manifest.get("cases")
    if not isinstance(expected_cases, list) or len(expected_cases) != 268:
        raise ReceiptError("Expected the 268 reviewed selector cases")
    sources, methods, passed, summaries = [], [], [], []
    for line in lines:
        if line.startswith(("FAIL", "SKIP")):
            raise ReceiptError(f"Failed or skipped case: {line}")
        if line.startswith("PASS "):
            passed.append(line[5:])
        elif line.startswith("SOURCE_FILE "):
            match = re.fullmatch(r"SOURCE_FILE (\S+) ([0-9A-F]{64})", line)
            if not match:
                raise ReceiptError(f"Malformed source file receipt: {line}")
            sources.append(match.groups())
        elif line.startswith("SOURCE "):
            match = re.fullmatch(r"SOURCE (\S+) ([0-9A-F]{12})", line)
            if not match:
                raise ReceiptError(f"Malformed source method receipt: {line}")
            methods.append(match.groups())
        elif line.startswith("RESULT"):
            summaries.append(line)
    inventory("case", expected_cases, passed)
    inventory("source file", manifest.get("sourceFiles"), [name for name, _ in sources])
    inventory("source method", manifest.get("sourceMethods"), [name for name, _ in methods])
    if summaries != [f"RESULT {len(expected_cases)} passed, 0 failed; native action/game boundary simulated"]:
        raise ReceiptError(f"Missing, duplicate, or incorrect result summary: {summaries}")
    for path, digest in sources:
        target = (root / path).resolve()
        if not target.is_relative_to(root) or not target.is_file():
            raise ReceiptError(f"Invalid source file path: {path}")
        if normalized_source_digest(target) != digest.lower():
            raise ReceiptError(f"Source text digest mismatch: {path}")
    return {
        "passedCases": passed,
        "sourceFiles": [{"path": path, "normalizedUtf8Sha256": digest.lower()} for path, digest in sources],
        "sourceMethods": [{"name": name, "fingerprint": digest.lower()} for name, digest in methods],
        "summary": summaries[0],
    }


def negative_controls(lines, manifest, root):
    case = next(i for i, line in enumerate(lines) if line.startswith("PASS "))
    summary = next(i for i, line in enumerate(lines) if line.startswith("RESULT"))
    source = next(i for i, line in enumerate(lines) if line.startswith("SOURCE_FILE "))
    method = next(i for i, line in enumerate(lines) if line.startswith("SOURCE "))
    source_line = lines[source]
    bad_digest = ("0" if source_line[-64] != "0" else "1") + source_line[-63:]
    def replace(index, value):
        return lines[:index] + [value] + lines[index + 1:]
    mutations = {
        "red-case": replace(case, "FAIL " + lines[case][5:]),
        "skipped-case": replace(case, "SKIP " + lines[case][5:]),
        "missing-case": lines[:case] + lines[case + 1:],
        "duplicate-case": lines + [lines[case]],
        "missing-result": lines[:summary] + lines[summary + 1:],
        "duplicate-result": lines + [lines[summary]],
        "wrong-result": replace(summary, "RESULT 267 passed, 1 failed; native action/game boundary simulated"),
        "missing-source-file": lines[:source] + lines[source + 1:],
        "duplicate-source-file": lines + [source_line],
        "wrong-source-digest": replace(source, source_line[:-64] + bad_digest),
        "missing-source-method": lines[:method] + lines[method + 1:],
        "duplicate-source-method": lines + [lines[method]],
    }
    rejected = []
    for name, modified in mutations.items():
        try:
            validate(modified, manifest, root)
        except ReceiptError:
            rejected.append(name)
        else:
            raise ReceiptError(f"Negative control incorrectly passed: {name}")
    return rejected


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--log", type=Path, required=True)
    p.add_argument("--manifest", type=Path, required=True)
    p.add_argument("--source-root", type=Path, required=True)
    p.add_argument("--source-commit", required=True)
    p.add_argument("--source-tree", required=True)
    args = p.parse_args()
    try:
        if any(not re.fullmatch(r"[0-9a-f]{40}", x) for x in (args.source_commit, args.source_tree)):
            raise ReceiptError("Missing exact source identity")
        raw = args.log.read_bytes()
        manifest = json.loads(args.manifest.read_text(encoding="utf-8-sig"))
        lines = raw.decode("utf-8-sig").splitlines()
        root = args.source_root.resolve()
        result = validate(lines, manifest, root)
        result["negativeControls"] = negative_controls(lines, manifest, root)
        result.update(schema=1, profile="actual-source-selector-modeled-native-boundary",
                      sourceCommit=args.source_commit, sourceTree=args.source_tree,
                      testLogSha256=sha(raw), requiredManifestSha256=sha(args.manifest.read_bytes()))
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return 0
    except (ReceiptError, OSError, UnicodeError, ValueError, TypeError) as exc:
        print(f"Ranged selection receipt rejected: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
