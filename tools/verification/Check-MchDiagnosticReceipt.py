"""Verify exact named actual-source diagnostic tests; fail closed on skipped or invalid evidence."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import sys
from collections import Counter

CASES = [
    "fresh skipped selector UI is pure",
    "same-time actual selector sample UI is explicitly retrospective",
    "later skipped selector UI does not roll plan or trackers forward",
    "dead actor UI observes no current selector sample",
    "out-of-combat UI cannot establish a new observation",
    "combat end with earlier selector sample is pure",
    "old rotation UI after selection changes is pure",
    "old MCH instance with changed native job cannot sample",
    "same-time preview does not rewrite actual sampled state",
    "failed selector attempt UI never claims a fresh completed sample",
    "actual selector can still refresh after skipped UI",
    "actual selector can still refresh after death and job state skips",
    "direct log of an actual sample adds no native probes",
    "logging on and off preserves exact actual selector probes and state",
    "logging toggles before repeated selection do not add speculative probes",
]
SOURCES = {
    "MCH.SourceSHA256.MCH_SyncPlus": "RotationSolver/RebornRotations/Ranged/MCH_SyncPlus.cs",
    "MCH.SourceSHA256.MCH_Plan": "RotationSolver/RebornRotations/Ranged/MCH_Plan.cs",
    "MCH.SourceSHA256.MCH_Reborn": "RotationSolver/Rotations/Ranged/Machinist/MCH_Reborn.cs",
    "MCH.ForkSHA256.MCH_Reborn": "RotationSolver/Rotations/Ranged/Machinist/MCH_Reborn.Fork.cs",
    "MCH.ForkSHA256.MCH_SyncPlus.Fru": "RotationSolver/RebornRotations/Ranged/MCH_SyncPlus.Fru.cs",
}
SUMMARY = f"MCH diagnostic purity: {len(CASES)} passed, 0 failed; actual rotation with modeled action/game boundary."

class ReceiptError(Exception):
    pass

def sha(data):
    return hashlib.sha256(data).hexdigest().upper()

def validate(lines, root):
    passed, summaries, sources = [], [], []
    for line in lines:
        if line.startswith(("FAIL", "SKIP")):
            raise ReceiptError("failed/skipped diagnostic: " + line)
        if line.startswith("PASS "):
            passed.append(line[5:])
        elif line.startswith("MCH diagnostic purity:"):
            summaries.append(line)
        elif line.startswith("SOURCE "):
            m = re.fullmatch(r"SOURCE (\S+) ([A-F0-9]{64})", line)
            if not m:
                raise ReceiptError("malformed compiled source receipt: " + line)
            sources.append(m.groups())
    if Counter(passed) != Counter(CASES):
        raise ReceiptError("missing, extra or duplicate diagnostic case receipt")
    if summaries != [SUMMARY]:
        raise ReceiptError("missing, duplicate or failed diagnostic summary")
    if Counter(name for name, _ in sources) != Counter(SOURCES.keys()):
        raise ReceiptError("missing, extra or duplicate compiled source receipt")
    for name, digest in sources:
        if sha((root / SOURCES[name]).read_bytes()) != digest:
            raise ReceiptError("compiled source digest mismatch: " + name)
    return {"passedCases": passed, "sourceDigests": dict(sources), "summary": summaries[0]}

def negative_controls(lines, root):
    c = next(i for i,x in enumerate(lines) if x.startswith("PASS "))
    s = next(i for i,x in enumerate(lines) if x.startswith("SOURCE "))
    result = next(i for i,x in enumerate(lines) if x == SUMMARY)
    def replace(i, text):
        return lines[:i] + [text] + lines[i+1:]
    bad = lines[s][:-64] + ("1" if lines[s][-64]=="0" else "0") + lines[s][-63:]
    cases = {
        "red": replace(c, "FAIL "+lines[c][5:]),
        "skip": replace(c, "SKIP "+lines[c][5:]),
        "missing": lines[:c]+lines[c+1:],
        "duplicate": lines+[lines[c]],
        "missing-summary": lines[:result]+lines[result+1:],
        "duplicate-summary": lines+[lines[result]],
        "wrong-source": replace(s,bad),
        "missing-source": lines[:s]+lines[s+1:],
        "duplicate-source": lines+[lines[s]],
    }
    for name, mutation in cases.items():
        try:
            validate(mutation,root)
        except ReceiptError:
            continue
        raise ReceiptError("negative control passed: "+name)
    return list(cases)

def main():
    p=argparse.ArgumentParser()
    p.add_argument("--log",type=Path,required=True)
    p.add_argument("--dll",type=Path,required=True)
    p.add_argument("--source-root",type=Path,required=True)
    p.add_argument("--source-commit",required=True)
    p.add_argument("--source-tree",required=True)
    args=p.parse_args()
    try:
        if not all(re.fullmatch("[0-9a-f]{40}",x) for x in (args.source_commit,args.source_tree)):
            raise ReceiptError("missing exact source identity")
        raw=args.log.read_bytes()
        lines=raw.decode("utf-8-sig").splitlines()
        root=args.source_root.resolve()
        result=validate(lines,root)
        result["negativeControls"]=negative_controls(lines,root)
        result.update(schema=1,profile="actual-source-selector-modeled-native-boundary",
                      sourceCommit=args.source_commit,sourceTree=args.source_tree,
                      logSha256=sha(raw),dllSha256=sha(args.dll.read_bytes()))
        print(json.dumps(result,indent=2))
        return 0
    except (ReceiptError,OSError,ValueError,UnicodeError) as err:
        print("MCH diagnostic receipt rejected: "+str(err),file=sys.stderr)
        return 1

if __name__=="__main__":
    sys.exit(main())
