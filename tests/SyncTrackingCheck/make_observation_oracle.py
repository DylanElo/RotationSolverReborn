from pathlib import Path
import argparse
import re
import subprocess

def rewrite(old, job, stage):
    patterns = {
        "SAM": r"private IBattleChara\? SchedulerTarget => _burstCandidateTarget\s*\?\? \(CurrentTarget\?\.IsEnemy\(\) == true \? CurrentTarget : HostileTarget\);",
        "VPR": r"private IBattleChara\? SchedulerTarget => _burstCandidateTarget \?\? CurrentTarget \?\? HostileTarget;",
    }
    expression = "CurrentTarget?.IsEnemy() == true ? CurrentTarget : HostileTarget" if job=="SAM" else "CurrentTarget ?? HostileTarget"
    old,n = re.subn(patterns[job], lambda m: m[0]+"\n\tprivate IBattleChara? ActualSchedulerTarget => "+expression+";", old)
    assert n==1
    start=old.index("private void UpdateExpectedPartyBuffs()")
    end=old.index("\n\t}",start)+3
    body=old[start:end]
    assert body.count("SchedulerTarget")==2
    body=body.replace("SchedulerTarget","ActualSchedulerTarget")
    if stage>=2:
        body,n=re.subn(r"\t\tif \(encounterTime == _lastPartyBuffScanAt\s*&& InCombat == _lastPartyBuffScanInCombat\s*&& buffsVersion == _lastPartyBuffScanVersion\s*&& targetId == _lastPartyBuffScanTarget\)\s*\{\s*return;\s*\}\s*","",body)
        assert n==1
    old=old[:start]+body+old[end:]
    orig="=> _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, IsCurrentTargetBoss, EncounterTime);"
    new="=> _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, ActualSchedulerTarget?.IsBossFromIcon() == true, EncounterTime);"
    if stage>=3:
        new="""{
        var actor = ActualSchedulerTarget;
        var engagedBoss = InCombat && actor is { IsTargetable: true } && actor.IsEnemy() && actor.InCombat() && actor.IsBossFromIcon();
        _dungeon.Update(AutomaticDungeon, DataCenter.TerritoryID, InCombat, engagedBoss, EncounterTime);
    }"""
    assert old.count(orig)==1
    old=old.replace(orig,new)
    return old

def generate(base,dest,stage):
    # Refuse a different source bundle, even when unrelated tests are newer.
    pinned="a7918b8a5d9bc2e04e7bbee3b721648ade198df0"
    def exact(path):
        expected=subprocess.check_output(["git","-C",str(base),"show",f"{pinned}:{path.as_posix()}"])
        actual=(base/path).read_bytes()
        # Git checkout may convert LF to CRLF, but content otherwise must be exact.
        assert actual.replace(b"\r\n",b"\n")==expected.replace(b"\r\n",b"\n"), path
        return actual
    rb=Path("RotationSolver/RebornRotations")
    for sub in ["Shared","Melee","Ranged","Magical"]:
        (dest/rb/sub).mkdir(parents=True,exist_ok=True)
    for p in (base/rb/"Shared").glob("*.cs"):
        (dest/rb/"Shared"/p.name).write_bytes(exact(rb/"Shared"/p.name))
    for job,sub in [("SAM","Melee"),("VPR","Melee"),("MCH","Ranged"),("BLM","Magical")]:
        path=rb/sub/(job+"_SyncPlus.cs")
        if job not in ("SAM","VPR"):
            (dest/path).write_bytes(exact(path))
        else:
            (dest/path).write_text(rewrite(exact(path).decode("utf-8-sig").replace("\r\n","\n"),job,stage),encoding="utf-8")
if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("base",type=Path)
    p.add_argument("dest",type=Path)
    p.add_argument("stage",type=int,choices=[1,2,3])
    a=p.parse_args(); generate(a.base,a.dest,a.stage)
