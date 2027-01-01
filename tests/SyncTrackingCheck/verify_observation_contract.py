"""Mandatory scoped observation contract. Never records/replaces a golden.
The lower-level SyncTrackingCheck default remains a deliberately red historical
diagnostic for SAM/VPR. This runner covers every job and exact old C0 hashes,
plus separate historical and independent old-source C3 equivalence.
"""
import argparse
import hashlib
import itertools
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from make_observation_oracle import (
    PINNED, PATHS, materialize, normalized, pinned_sources, require, stage_sources,
)

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
JOBS = ("MCH", "VPR", "SAM", "BLM")
CHANGED = ("VPR", "SAM")
UNCHANGED = ("MCH", "BLM")
RANDOM_ROWS = 600_000
HISTORY_ROWS = 174_496
HISTORY_REFERENCE = {
    "MCH":"C6D0E4F01120FEB84530F879B3051D69D8734D11C85B9A059B41AEFA2850F586",
    "VPR":"0B0B8C1293FED52F97B3D0B399CD02C6E81140A1BA41BC25BB91FDCEAEE3849B",
    "SAM":"B7F588D3D4C2A23641A40E7795590CF150E740455B965C75C0F71F6660D815D8",
    "BLM":"FF07A0DB44F2CDA8F9C2D55C2696F2C9D57F8E83F6D33D404BBC3E1D4E1AC864",
}
OLD_RANDOM_REFERENCE = {
    "VPR":"3FBB5EEEA85D6CD0F9646AFB90C4F66F0404808CC812269F88C38501728C690F",
    "SAM":"1E53709CD0ADD8AACCF80DE81370E15540C69891E29FCDA0E69B7BD2BF36267F",
}
C3_RANDOM_REFERENCE = {
    "VPR":"B2A1CF692A91DF9CB0E25CFD846F07E1CD7BDB7FAE113C4A09FAEF264BDABB22",
    "SAM":"5162C6001687D76AC9F5BEE36A99481A37220EE7BB2C8E5750CD86378F66ED36",
}
INTENTIONAL_FULL_DIAGNOSTIC = {
    "VPR":"663EA6736467F8072B28B0AC53124F34EBA81551B3EFDF7441D9F2DDA63D61B8",
    "SAM":"64E1EC89B16E926A1E19DA0F478E668677E0A01A80F86BEFC059657F43539C2C",
}
INTENTIONAL_OLD_RANDOM_DIFF = {"VPR":302_717,"SAM":140_233}
def sha(data):
    return hashlib.sha256(data).hexdigest().upper()

def git(repo, *args):
    return subprocess.check_output(["git","-C",str(repo),*args])

def expected_map(raw):
    rows=raw.decode("utf-8-sig").splitlines()
    result={}
    for row in rows:
        match=re.fullmatch(r"(MCH|VPR|SAM|BLM) ([0-9A-F]{64})",row)
        require(match is not None,f"Invalid expected row: {row}")
        job,digest=match.groups()
        require(job not in result,f"Duplicate expected job: {job}")
        result[job]=digest
    require(set(result)==set(JOBS),"Expected inventory is not exactly all four jobs")
    return result

def verify_sources(sources, expected, label):
    actual={p.as_posix():sha(raw).lower() for p,raw in sources.items()}
    require(actual==expected,f"{label} exact canonical source hash/inventory mismatch")
    return actual

def parse_output(log, jobs, random_rows, history_rows, verdict):
    results={}; counts={}
    for line in log.splitlines():
        match=re.fullmatch(r"(PASS|FAIL|DIAG) (MCH|VPR|SAM|BLM) tracker(?: subset)? trace ([0-9A-F]{64})",line)
        if match:
            status,job,digest=match.groups()
            require(job not in results,f"Duplicate hash for {job}")
            require(status==verdict,f"Unexpected {job} verdict: {status}")
            results[job]=digest
        row=re.fullmatch(r"ROWS (MCH|VPR|SAM|BLM) random=(\d+) historical=(\d+)",line)
        if row:
            job,n,m=row.groups()
            require(job not in counts,f"Duplicate row count for {job}")
            counts[job]={"random":int(n),"historical":int(m)}
    require(set(results)==set(jobs) and set(counts)==set(jobs),
        f"Incomplete/extra jobs: hashes={sorted(results)}, rows={sorted(counts)}, required={sorted(jobs)}")
    for job in jobs:
        require(counts[job]=={"random":random_rows,"historical":history_rows},
            f"{job} incomplete row coverage {counts[job]}")
    return {j:{"sha256":results[j],**counts[j]} for j in jobs}

def compare_trace(a,b,expected_n=RANDOM_ROWS,steps=150,expected_differences=0):
    old=hashlib.sha256();new=hashlib.sha256();n=0;differences=0
    with a.open("rb") as fa,b.open("rb") as fb:
        for i,(x,y) in enumerate(itertools.zip_longest(fa,fb)):
            require(x is not None and y is not None,f"Unequal trace lengths at row {i}")
            require(i<expected_n,f"Extra trace row {i}")
            expected_id=f"r{i//steps}.{i%steps}".encode()+b" "
            require(x.startswith(expected_id) and y.startswith(expected_id),f"Wrong/missing row identity at {i}")
            if x!=y:
                differences+=1
                require(differences<=expected_differences,f"Unexplained delta at {expected_id.decode().strip()}")
            old.update(x);new.update(y);n+=1
    require(n==expected_n,f"Missing rows: {n}/{expected_n}")
    require(differences==expected_differences,f"Expected {expected_differences} intentional old deltas, found {differences}")
    return {"rows":n,"c3Sha256":old.hexdigest().upper(),"candidateSha256":new.hexdigest().upper(),"differences":differences}

def verify_inventory(folder,jobs):
    require({p.name for p in folder.iterdir()}=={j+".trace" for j in jobs},
        f"Missing or extra trace files: {folder}")

def run_contract(repo,dll,dotnet,source_commit,report):
    require(re.fullmatch(r"[0-9a-fA-F]{40}",source_commit) is not None,"Full source commit required")
    require(git(repo,"rev-parse","HEAD").decode().strip()==source_commit.lower(),"Source commit does not match checkout")
    require(dll.is_file(),"Missing compiled SyncTrackingCheck")
    baseline=HERE/"expected.txt"
    original=normalized(git(repo,"show",f"{PINNED}:tests/SyncTrackingCheck/expected.txt"))
    require(normalized(baseline.read_bytes())==original,"Frozen original expected.txt was modified")
    old_hashes=expected_map(original)
    require(expected_map((HERE/"expected-historical-only.txt").read_bytes())==HISTORY_REFERENCE,
        "Frozen historical-only expected file changed")
    manifest=json.loads((HERE/"observation-oracle/canonical-source-sha256.json").read_text(encoding="utf-8-sig"))
    generator=HERE/"make_observation_oracle.py"
    generator_hash=sha(normalized(generator.read_bytes()))
    require(manifest["schema"]==1 and manifest["pinnedCommit"]==PINNED and manifest["generatorSha256"]==generator_hash,
        "Pinned source generator/manifest mismatch")
    c0=pinned_sources(repo); c3=stage_sources(c0,3)
    c0_hashes=verify_sources(c0,manifest["c0"],"C0 pinned")
    c3_hashes=verify_sources(c3,manifest["c3"],"C3 transformed")
    current={}
    for path in PATHS:
        data=normalized((repo/path).read_bytes())
        require(data==normalized(git(repo,"show",f"{source_commit}:{path.as_posix()}")),
            f"Current source differs from exact commit: {path}")
        current[path.as_posix()]=sha(data)
    # Tracker Roslyn loads a copied Boundary.cs.txt at runtime. Prove the
    # input fixture and mandatory scripts match the exact source commit.
    harness_paths = [
        "tests/SyncTrackingCheck/Program.cs",
        "tests/SyncTrackingCheck/Boundary.cs.txt",
        "tests/SyncTrackingCheck/SyncTrackingCheck.csproj",
        "tests/SyncTrackingCheck/verify_observation_contract.py",
        "tests/SyncTrackingCheck/make_observation_oracle.py",
        "tests/SyncTrackingCheck/observation-oracle/canonical-source-sha256.json",
        "tests/SyncTrackingCheck/expected.txt",
        "tests/SyncTrackingCheck/expected-historical-only.txt",
    ]
    harness_hashes={}
    for rel in harness_paths:
        raw=normalized((repo/rel).read_bytes())
        require(raw==normalized(git(repo,"show",f"{source_commit}:{rel}")),
            f"Tracker harness input differs from exact commit: {rel}")
        harness_hashes[rel]=sha(raw)
    runtime_boundary=dll.parent/"Boundary.cs.txt"
    require(runtime_boundary.is_file() and sha(normalized(runtime_boundary.read_bytes()))==
            harness_hashes["tests/SyncTrackingCheck/Boundary.cs.txt"],
        "Runtime copied tracker boundary differs from exact-source fixture")
    # A new shared source changes what the extractor compiles; require review.
    shared={p.relative_to(repo).as_posix() for p in (repo/"RotationSolver/RebornRotations/Shared").glob("*.cs")}
    require(shared=={p.as_posix() for p in PATHS if p.parent.name=="Shared"},"Current shared source inventory changed")
    require(report.resolve() not in {baseline.resolve(),(HERE/"expected-historical-only.txt").resolve(),
        (HERE/"observation-oracle/canonical-source-sha256.json").resolve()},"Report must not overwrite evidence")
    require(not report.exists(),"Refusing to overwrite an existing report; use a new evidence path")
    result={"schema":1,"sourceCommit":source_commit.lower(),"pinnedCommit":PINNED,"differences":[],
        "sourceHashes":{"C0":c0_hashes,"C3":c3_hashes,"candidate":current,"harness":harness_hashes},
        "generatorSha256":generator_hash,"runnerSha256":sha(normalized(Path(__file__).read_bytes())),
        "dllSha256":sha(dll.read_bytes()),"groups":{}}
    with tempfile.TemporaryDirectory(prefix="rsr-observation-contract-") as scratch:
        scratch=Path(scratch)
        materialize(c0,scratch/"c0-source");materialize(c3,scratch/"c3-source")
        def execute(label,arguments,jobs,n,m,verdict,expected=None,expected_exit=0):
            print("== "+label,flush=True)
            process=subprocess.run([dotnet,str(dll),*map(str,arguments)],cwd=repo,
                text=True,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,timeout=600)
            print(process.stdout,flush=True)
            require(process.returncode==expected_exit,f"{label} unexpected exit {process.returncode}, required {expected_exit}")
            actual=parse_output(process.stdout,jobs,n,m,verdict)
            if expected is not None:
                require({j:r["sha256"] for j,r in actual.items()}=={j:expected[j] for j in jobs},
                    f"{label} exact frozen hashes changed")
            result["groups"][label]=actual
            return actual
        # This old combined gate must pass every job under pinned C0.
        execute("pinned-C0-full",["--repo",scratch/"c0-source"],JOBS,RANDOM_ROWS,HISTORY_ROWS,"PASS",old_hashes)
        execute("pinned-C0-historical",["--repo",scratch/"c0-source","--historical-only"],
            JOBS,0,HISTORY_ROWS,"PASS",HISTORY_REFERENCE)
        # The unaffected jobs still run the full original golden on current source.
        execute("current-unchanged-full",["--jobs",",".join(UNCHANGED)],
            UNCHANGED,RANDOM_ROWS,HISTORY_ROWS,"PASS",old_hashes)
        execute("current-all-historical",["--historical-only"],JOBS,0,HISTORY_ROWS,"PASS",HISTORY_REFERENCE)
        # The original full changed-job diagnostic MUST remain exactly red in
        # the reviewed way, not absent, green or failing for another reason.
        execute("current-original-full-diagnostic",["--jobs",",".join(CHANGED)],
            CHANGED,RANDOM_ROWS,HISTORY_ROWS,"FAIL",INTENTIONAL_FULL_DIAGNOSTIC,expected_exit=1)
        # Fixed changed-job set; no CLI can omit one. Compare raw exact rows, not just hash totals.
        c0_dir=scratch/"c0-traces";c3_dir=scratch/"c3-traces";current_dir=scratch/"current-traces"
        old_result=execute("C0-changed-random",["--repo",scratch/"c0-source","--jobs",",".join(CHANGED),"--random-only","--dump",c0_dir],
            CHANGED,RANDOM_ROWS,0,"DIAG",OLD_RANDOM_REFERENCE)
        c3_result=execute("C3-random",["--repo",scratch/"c3-source","--jobs",",".join(CHANGED),"--random-only","--dump",c3_dir],
            CHANGED,RANDOM_ROWS,0,"DIAG",C3_RANDOM_REFERENCE)
        candidate_result=execute("current-changed-random",["--jobs",",".join(CHANGED),"--random-only","--dump",current_dir],
            CHANGED,RANDOM_ROWS,0,"DIAG",C3_RANDOM_REFERENCE)
        verify_inventory(c0_dir,CHANGED);verify_inventory(c3_dir,CHANGED);verify_inventory(current_dir,CHANGED)
        result["rowComparisons"]={}
        result["intentionalOldDivergence"]={}
        for job in CHANGED:
            row=compare_trace(c3_dir/(job+".trace"),current_dir/(job+".trace"))
            require(row["c3Sha256"]==c3_result[job]["sha256"] and row["candidateSha256"]==candidate_result[job]["sha256"],
                f"{job} trace data does not match emitted hash")
            result["rowComparisons"][job]=row
            old=compare_trace(c0_dir/(job+".trace"),current_dir/(job+".trace"),expected_differences=INTENTIONAL_OLD_RANDOM_DIFF[job])
            require(old["c3Sha256"]==old_result[job]["sha256"] and old["candidateSha256"]==candidate_result[job]["sha256"],
                f"{job} old divergence trace does not match emitted hashes")
            old["oldSha256"]=old.pop("c3Sha256")
            result["intentionalOldDivergence"][job]=old
    report.parent.mkdir(parents=True,exist_ok=True)
    require(git(repo,"rev-parse","HEAD").decode().strip()==source_commit.lower(),"Source checkout changed during observation gate")
    for rel,expected in {**current,**harness_hashes}.items():
        require(sha(normalized((repo/rel).read_bytes()))==expected,"Source/harness changed during observation gate: "+rel)
    require(sha(normalized(runtime_boundary.read_bytes()))==harness_hashes["tests/SyncTrackingCheck/Boundary.cs.txt"],
        "Runtime copied tracker boundary changed during gate")
    require(sha(dll.read_bytes())==result["dllSha256"],"Tracker DLL changed during observation gate")
    with report.open("x",encoding="utf-8") as stream:
        json.dump(result,stream,indent=2,sort_keys=True);stream.write("\n")
    print("PASS mandatory observation contract: pinned C0 all, current MCH/BLM full, all historical, SAM/VPR 1,200,000 exact C3 rows")
    return result

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dll",required=True,type=Path)
    p.add_argument("--dotnet",default="dotnet")
    p.add_argument("--source-commit",required=True)
    p.add_argument("--report",required=True,type=Path)
    a=p.parse_args()
    try:
        run_contract(REPO,a.dll.resolve(),a.dotnet,a.source_commit,a.report.resolve())
        return 0
    except (OSError,ValueError,KeyError,RuntimeError,subprocess.SubprocessError) as e:
        print("Observation contract FAIL: "+str(e),file=sys.stderr)
        return 1
if __name__=="__main__":
    sys.exit(main())
