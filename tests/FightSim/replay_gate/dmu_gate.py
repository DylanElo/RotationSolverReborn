"""Freeze distinct synthetic DMU full-fight outcomes; never rebaseline on failure."""
import argparse
import json
from pathlib import Path
import subprocess
import sys

from replay_gate import digest, normalize, read, ReplayError

HERE = Path(__file__).resolve().parent
BASELINE = HERE / 'dmu-baseline.json'
CASES = [
    'nominal', 'early-bound', 'asymmetric-p3-fast-p4', 'slow-push', 'no-plan'
]
EXPECTED = [(case, seed) for case in CASES for seed in (0, 1)]


def summary(stdout):
    records = [json.loads(line[len('DMU_REPLAY '):])
               for line in stdout.splitlines() if line.startswith('DMU_REPLAY ')]
    if [(r.get('scenario'), r.get('seed')) for r in records] != EXPECTED:
        raise ReplayError('missing, duplicated or misordered DMU scenario/seed')
    out = {}
    for row in records:
        record = normalize(row)
        if len(record['phases']) != 5 or not record['transitions'] or not record['wildfires'] or not record['casts'] or not record['applications']:
            raise ReplayError('incomplete DMU replay')
        casts, apps = record.pop('casts'), record.pop('applications')
        record.update(castCount=len(casts), applicationCount=len(apps),
                      castSha256=digest(casts), applicationSha256=digest(apps))
        out[f"{record['scenario']}/{record['seed']}"] = record
    return out


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dll', type=Path, required=True)
    p.add_argument('--dotnet', default='dotnet')
    p.add_argument('--source-commit', required=True)
    p.add_argument('--report', required=True, type=Path)
    p.add_argument('--record', action='store_true', help='record a review candidate, not the committed reference')
    args = p.parse_args()
    if args.report.resolve() == BASELINE.resolve():
        raise ReplayError('report cannot overwrite committed baseline')
    run = subprocess.run([args.dotnet, str(args.dll.resolve()), '--check-dmu-full-replay'],
                         capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=300)
    if run.returncode:
        raise ReplayError(f'DMU simulator exited {run.returncode}: ' + '\n'.join(l for l in run.stderr.splitlines() if len(l) < 1000))
    rows = summary(run.stdout)
    report = {'schema': 1, 'sourceCommit': args.source_commit, 'cases': rows}
    differences = []
    if not args.record:
        expected = read(BASELINE)
        if expected['schema'] != 1 or set(expected['cases']) != set(rows):
            raise ReplayError('invalid or incomplete DMU baseline')
        for key in rows:
            old, new = expected['cases'][key], rows[key]
            for field in sorted(set(old) | set(new)):
                if old.get(field) != new.get(field):
                    differences.append(f'{key}: {field} changed')
        report['differences'] = differences
    args.report.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    for key, row in rows.items():
        print(f"{key}: {row['castCount']} casts, {len(row['wildfires'])} modeled Wildfires")
    for difference in differences:
        print(difference, file=sys.stderr)
    print(f'{len(rows)} DMU scenarios/seeds; {len(differences)} differences')
    return 1 if differences else 0


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (ReplayError, OSError, ValueError, KeyError, subprocess.TimeoutExpired) as e:
        print(f'DMU replay gate failed: {e}', file=sys.stderr)
        sys.exit(1)
