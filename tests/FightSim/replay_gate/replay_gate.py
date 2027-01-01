"""Deterministic offline regression gate for the checked-in FightSim corpus."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import re
import subprocess
import sys

HERE = Path(__file__).resolve().parent
SIM = HERE.parent
SCHEMA = 1

class ReplayError(Exception):
    pass


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), ensure_ascii=True, allow_nan=False).encode()


def digest(value):
    return hashlib.sha256(canonical(value)).hexdigest()


def normalize(value):
    # Round numerical model noise, not event order. Times stay accurate to 0.1 ms.
    if isinstance(value, float):
        if not math.isfinite(value):
            raise ReplayError('non-finite number in replay')
        return round(value, 4)
    if isinstance(value, list):
        return [normalize(x) for x in value]
    if isinstance(value, dict):
        return {k: normalize(v) for k, v in value.items()}
    return value


def summarize(stdout, seeds):
    seed_records = []
    refs = []
    for line in stdout.splitlines():
        if line.startswith('SEED '):
            seed_records.append(json.loads(line[5:]))
        elif line.startswith('REFERENCE '):
            refs.append(json.loads(line[10:]))
    if [x.get('seed') for x in seed_records] != seeds or len(refs) != 1:
        raise ReplayError('missing, duplicate, or misordered seed/reference records')
    result = {'reference': normalize(refs[0]), 'seeds': []}
    for row in seed_records:
        casts = [x for x in row['casts'] if not x['action'].startswith('NOTE ')]
        applications = row['applications']
        if not casts or not applications or not row['phase'] or not row['byAction']:
            raise ReplayError('empty modeled actions, phases, or damage record')
        # CastIndex is an index into Game.Casts, including diagnostics. Translate it to
        # the actual action ordinal so adding a NOTE does not look like changed behavior.
        index = {}; ordinal = 0
        for i, event in enumerate(row['casts']):
            if not event['action'].startswith('NOTE '):
                index[i] = ordinal
                ordinal += 1
        semantic_apps = []
        for app in applications:
            app = dict(app)
            ci = app['CastIndex']
            if ci >= 0:
                if ci not in index:
                    raise ReplayError('damage application refers to a non-action cast')
                app['CastIndex'] = index[ci]
            semantic_apps.append(app)
        result['seeds'].append({'seed': row['seed'], 'total': normalize(row['total']),
            'phase': normalize(row['phase']), 'byAction': normalize(row['byAction']),
            'casts': len(casts), 'applications': len(applications),
            'castSha256': digest(normalize(casts)), 'applicationSha256': digest(normalize(semantic_apps))})
    # HP verdicts are part of the model output; retain them even when baseline is already FAIL.
    result['hpChecks'] = [' '.join(line.split()) for line in stdout.splitlines()
                          if re.match(r'^P[23] (Usurper|Oracle)\s+.*\s+(pass|FAIL)\s*$', line)]
    return result


def compare(expected, actual):
    differences = []
    for case in sorted(set(expected) | set(actual)):
        if case not in expected or case not in actual:
            differences.append(f'{case}: missing from {"baseline" if case not in expected else "candidate"}')
            continue
        e, a = expected[case], actual[case]
        for field in sorted(set(e) | set(a)):
            if field != 'seeds' and e.get(field) != a.get(field):
                differences.append(f'{case}: {field} changed')
        es, ass = e.get('seeds', []), a.get('seeds', [])
        if len(es) != len(ass):
            differences.append(f'{case}: seed count {len(es)} -> {len(ass)}')
        for old, new in zip(es, ass):
            for field in sorted(set(old) | set(new)):
                if old.get(field) != new.get(field):
                    detail = f' ({old.get(field)} -> {new.get(field)})' if field in ('total','casts','applications','seed','phase') else ''
                    differences.append(f'{case} seed {old.get("seed")}: {field} changed{detail}')
    return differences


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def run(args):
    manifest = read(HERE / 'cases.json')
    if manifest['schema'] != SCHEMA or not manifest['cases']:
        raise ReplayError('unsupported or empty case manifest')
    config = args.config.resolve()
    if not args.dll.is_file() or not config.is_file():
        raise ReplayError('FightSim assembly or explicit config is missing; build the intended checkout first')
    seeds = manifest['seeds']
    if seeds != list(range(len(seeds))) or not seeds:
        raise ReplayError('seeds must be consecutive starting at zero')
    results = {}
    for c in manifest['cases']:
        case = c['id']
        if case in results: raise ReplayError('duplicate case '+case)
        timeline = (SIM / 'timelines' / c['file']).resolve()
        if not timeline.is_relative_to((SIM / 'timelines').resolve()):
            raise ReplayError('timeline escapes fixture folder')
        entry = read(timeline)
        if not results:
            target_check = subprocess.run([args.dotnet, str(args.dll.resolve()), str(timeline), '--check-target-prefix'],
                                          capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=60)
            if target_check.returncode:
                raise ReplayError('target prefix check failed: ' + target_check.stderr[-2000:])
            print(target_check.stdout.strip(), flush=True)
        job = entry.get('job') or 'BRD'
        if job != c['job']: raise ReplayError('unexpected timeline job for '+case)
        cmd = [args.dotnet, str(args.dll.resolve()), str(timeline), '--seeds', str(len(seeds)),
               '--seed-report', '--config', str(config)]
        if c.get('rotation'): cmd += ['--rotation', c['rotation']]
        completed = subprocess.run(cmd, capture_output=True, text=True, encoding='utf-8', errors='replace', timeout=180)
        if completed.returncode:
            raise ReplayError(f'{case}: simulator exited {completed.returncode}; inspect locally using manifest case and explicit config')
        summary = summarize(completed.stdout, seeds)
        summary['fixtureSha256'] = digest(entry)
        summary['job'] = job
        summary['rotation'] = c.get('rotation')
        results[case] = summary
        print(f'{case}: {len(summary["seeds"])} seeds, {summary["seeds"][0]["casts"]} casts in seed 0', flush=True)
    report = {'schema': SCHEMA, 'sourceCommit': args.source_commit,
              'manifestSha256': digest(manifest), 'configSha256': digest(read(config)), 'cases': results}
    return report


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dll', type=Path, required=True)
    p.add_argument('--dotnet', default='dotnet')
    p.add_argument('--config', type=Path, default=HERE/'config.json')
    p.add_argument('--source-commit', required=True, help='exact commit from which DLL was built')
    p.add_argument('--baseline', type=Path, default=HERE/'baseline.json')
    p.add_argument('--report', type=Path, required=True, help='candidate summary, never baseline')
    p.add_argument('--record', action='store_true', help='explicitly record a new candidate baseline to --report; never auto-promote')
    args = p.parse_args()
    try:
        if not re.fullmatch(r'[0-9a-fA-F]{40}',args.source_commit): raise ReplayError('source commit must be full SHA')
        if args.report.resolve() == args.baseline.resolve(): raise ReplayError('report must not overwrite baseline')
        report = run(args)
        errors = []
        if not args.record:
            expected = read(args.baseline)
            for key in ('schema','manifestSha256','configSha256'):
                if expected.get(key) != report[key]: errors.append(key+' changed: review corpus/config explicitly')
            errors += compare(expected['cases'], report['cases'])
            report['baselineCommit'] = expected['sourceCommit']
            report['differences'] = errors
        args.report.parent.mkdir(parents=True,exist_ok=True)
        args.report.write_text(json.dumps(report,indent=2,sort_keys=True)+'\n',encoding='utf-8')
        for error in errors: print(error, file=sys.stderr)
        print(f'{len(report["cases"])} timelines; {len(errors)} differences; {"recorded, not approved" if args.record else "FAIL" if errors else "PASS"}')
        return int(bool(errors))
    except (ReplayError,OSError,ValueError,KeyError,TypeError,subprocess.TimeoutExpired) as exc:
        print(f'Replay gate failed: {exc}',file=sys.stderr)
        return 2

if __name__ == '__main__': sys.exit(main())
