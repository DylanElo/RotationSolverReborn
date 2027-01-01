from pathlib import Path
import argparse
import re
import subprocess

PINNED = "a7918b8a5d9bc2e04e7bbee3b721648ade198df0"
RB = Path("RotationSolver/RebornRotations")
PATHS = [RB/"Shared/SyncTracking.cs", RB/"Melee/SAM_SyncPlus.cs", RB/"Melee/VPR_SyncPlus.cs", RB/"Ranged/MCH_SyncPlus.cs", RB/"Magical/BLM_SyncPlus.cs"]

def require(condition, message):
    if not condition:
        raise RuntimeError(message)

def rewrite(old, job, stage):
    patterns = {
        "SAM": r"private IBattleChara\? SchedulerTarget => _burstCandidateTarget\s*\?\? \(CurrentTarget\?\.IsEnemy\(\) == true \? CurrentTarget : HostileTarget\);",
        "VPR": r"private IBattleChara\? SchedulerTarget => _burstCandidateTarget \?\? CurrentTarget \?\? HostileTarget;",
    }
    expression = "CurrentTarget?.IsEnemy() == true ? CurrentTarget : HostileTarget" if job=="SAM" else "CurrentTarget ?? HostileTarget"
    old,n = re.subn(patterns[job], lambda m: m[0]+"\n\tprivate IBattleChara? ActualSchedulerTarget => "+expression+";", old)
    require(n==1,f"{job}: expected one exact transformation, found {n}")
    start=old.index("private void UpdateExpectedPartyBuffs()")
    end=old.index("\n\t}",start)+3
    body=old[start:end]
    require(body.count("SchedulerTarget")==2,f"{job}: unexpected old observation target references")
    body=body.replace("SchedulerTarget","ActualSchedulerTarget")
    if stage>=2:
        body,n=re.subn(r"\t\tif \(encounterTime == _lastPartyBuffScanAt\s*&& InCombat == _lastPartyBuffScanInCombat\s*&& buffsVersion == _lastPartyBuffScanVersion\s*&& targetId == _lastPartyBuffScanTarget\)\s*\{\s*return;\s*\}\s*","",body)
        require(n==1,f"{job}: expected one exact transformation, found {n}")
    old=old[:start]+body+old[end:]
    orig="=> _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, IsCurrentTargetBoss, EncounterTime);"
    new="=> _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, ActualSchedulerTarget?.IsBossFromIcon() == true, EncounterTime);"
    if stage>=3:
        new="""{
        var actor = ActualSchedulerTarget;
        var engagedBoss = InCombat && actor is { IsTargetable: true } && actor.IsEnemy() && actor.InCombat() && actor.IsBossFromIcon();
        _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, engagedBoss, EncounterTime);
    }"""
    require(old.count(orig)==1,f"{job}: unexpected old dungeon tracker body")
    old=old.replace(orig,new)
    return old

def normalized(data):
    return data.replace(b"\r\n",b"\n")

def pinned_sources(repo):
    # No network or branch-following: exact immutable object must be available.
    names=subprocess.check_output(["git","-C",str(repo),"ls-tree","-r","--name-only",PINNED,"--",(RB/"Shared").as_posix()]).decode().splitlines()
    shared={x for x in names if x.endswith(".cs")}
    require(shared=={p.as_posix() for p in PATHS if p.parent.name=="Shared"},"Pinned shared source inventory mismatch")
    return {path:normalized(subprocess.check_output(["git","-C",str(repo),"show",f"{PINNED}:{path.as_posix()}"])) for path in PATHS}

def stage_sources(sources,stage):
    require(stage in (0,1,2,3),"Unknown oracle stage")
    require(set(sources)==set(PATHS),"Missing or duplicate source files")
    result={}
    for path,raw in sources.items():
        job=path.name[:3]
        if job in ("SAM","VPR") and stage:
            raw=rewrite(raw.decode("utf-8-sig"),job,stage).encode("utf-8")
        result[path]=raw
    return result

def materialize(sources,dest):
    for path,raw in sources.items():
        output=dest/path
        output.parent.mkdir(parents=True,exist_ok=True)
        output.write_bytes(raw)

def generate(base,dest,stage):
    sources=pinned_sources(base)
    # A supplied checkout is only a convenience: compare its entire file bundle.
    for path,raw in sources.items():
        require(normalized((base/path).read_bytes())==raw,f"Pinned worktree mismatch: {path}")
    materialize(stage_sources(sources,stage),dest)

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("base",type=Path)
    p.add_argument("dest",type=Path)
    p.add_argument("stage",type=int,choices=[1,2,3])
    a=p.parse_args(); generate(a.base,a.dest,a.stage)
