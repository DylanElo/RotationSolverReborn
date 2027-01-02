"""Independent source mutants; they must fail the exact named chain-outcome assertion.

Mutate only the copied text template consumed by the replay's actual dynamic compiler.
Never modify the compiled runner, production code, fixture, golden, or checked-out source.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile


MUTANTS = (
    ("terminal-always-censored", "if(lastObserved!.Value<=start.Deadline)",
     "if(true)", "missing expiry after observed deadline must be invalid"),
    ("early-expiry-accepted", "if(e.At<=start.Deadline||",
     "if(e.At<start.Deadline||", "early expiry cannot pass"),
    ("premature-completion-accepted", "if(remaining!=1||e.Remaining!=0||",
     "if(e.Remaining!=0||", "premature completion cannot pass"),
    ("restart-erased", 'if(start!=null)Record(Outcome.Restarted,e.At,"new Reawaken selected with older chain still open");',
     "/* mutated: discard previous chain */", "restart cannot be hidden by terminal censoring"),
)


def main() -> int:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--dll", type=Path, required=True)
    p.add_argument("--fixtures", type=Path, required=True)
    p.add_argument("--dotnet", default="dotnet")
    args = p.parse_args()
    dll = args.dll.resolve(strict=True)
    fixtures = args.fixtures.resolve(strict=True)
    template_name = "ReawakenChainEvidence.cs.txt"
    original = (dll.parent / template_name).read_text(encoding="utf-8")
    repository = Path(__file__).resolve().parents[2]
    production = (
        "RotationSolver/Rotations/Melee/Viper/VPR_Reborn.cs",
        "RotationSolver/RebornRotations/Melee/VPR_SyncPlus.cs",
        "RotationSolver/Rotations/Melee/Viper/ViperRotation.cs",
        "RotationSolver/Rotations/Core/CustomRotation_BMRTimeline.cs",
        "RotationSolver/RebornRotations/Shared/SyncTracking.cs",
    )
    with tempfile.TemporaryDirectory(prefix="vpr-chain-mutations-") as temporary:
        root = Path(temporary)
        copy = root / "runner"
        shutil.copytree(dll.parent, copy)
        sources = root / "sources"
        sources.mkdir()
        for relative in production:
            shutil.copy2(repository / relative, sources)
        for name, old, new, assertion in MUTANTS:
            if original.count(old) != 1:
                raise RuntimeError(f"{name}: mutation anchor missing or nonunique")
            (copy / template_name).write_text(original.replace(old, new), encoding="utf-8")
            execution = subprocess.run(
                [args.dotnet, str(copy / dll.name), "--fixtures", str(fixtures),
                 "--output", str(root / name), "--source-directory", str(sources), "--check-chain-outcomes"],
                capture_output=True, text=True, timeout=90, cwd=repository,
            )
            diagnostic = execution.stdout + "\n" + execution.stderr
            exact = "Chain-outcome check failed: " + assertion
            if execution.returncode == 0 or exact not in diagnostic:
                raise RuntimeError(f"{name}: expected specific assertion, got exit {execution.returncode}: {diagnostic}")
            print(f"PASS mutation {name}: exact assertion rejected", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
