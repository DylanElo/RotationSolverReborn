"""VPR production-policy replay gate, with anonymized encounter fixtures."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from replay_gate import HERE, ReplayError, digest, normalize, read

CASES = ('cruiser','dmu','fru','heavy','light')
FIXTURES = HERE/'vpr-fixtures'
FIELDS = ('t','name','gauge','coils','free','buffs','medicated','target','hunter','timing','finalKillIn','territoryId','baseId','candidateFinalKillIn')


def summarize(folder, fixtures=FIXTURES):
    summary = read(folder/'summary.json')
    if sorted(x['label'] for x in summary) != sorted(CASES):
        raise ReplayError('missing or duplicate VPR fights')
    result = {}
    for item in summary:
        label = item['label']
        if item['Illegal'] or item['GcdIdleSeconds'] > 2 or item['unfinished']:
            raise ReplayError(label+': illegal cast, active-target stall or unfinished sequence')
        if not item['counts'] or item['counts'].get('Reawaken',0) != item['counts'].get('Ouroboros',0):
            raise ReplayError(label+': incomplete Reawaken counts')
        timeline=read(folder/(label+'-timeline.json'))
        if not timeline: raise ReplayError(label+': missing modeled action trace')
        # Narrative decision reasons can change while behavior remains identical.
        data=[{k:row[k] for k in FIELDS} for row in timeline]
        result[label]={'fixtureSha256':digest(read(fixtures/(label+'.json'))),
                      'traceSha256':digest(normalize(data)), 'actions':len(data),
                      'summary':normalize({k:v for k,v in item.items() if k not in ('model','events','pages','label')})}
    return result


def compare_vpr(expected,actual):
    errors=[]
    for case in sorted(set(expected)|set(actual)):
        if case not in expected or case not in actual:
            errors.append(case+': missing case')
            continue
        for k in sorted(set(expected[case])|set(actual[case])):
            if expected[case].get(k)!=actual[case].get(k): errors.append(case+': '+k+' changed')
    return errors


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--dll',type=Path,required=True);p.add_argument('--dotnet',default='dotnet')
    p.add_argument('--source-commit',required=True);p.add_argument('--report',type=Path,required=True)
    p.add_argument('--baseline',type=Path,default=HERE/'vpr-baseline.json');p.add_argument('--record',action='store_true')
    args=p.parse_args()
    try:
        if not re.fullmatch(r'[0-9a-fA-F]{40}',args.source_commit): raise ReplayError('full source commit required')
        if args.report.resolve()==args.baseline.resolve(): raise ReplayError('report cannot overwrite baseline')
        if sorted(x.stem for x in FIXTURES.glob('*.json')) != sorted(CASES): raise ReplayError('unexpected or missing VPR fixtures')
        with tempfile.TemporaryDirectory(prefix='vpr-replay-') as temp:
            temp=Path(temp)
            # Frozen outputs remain the oracle comparison. The separate causal prefix
            # controls run the same compiled selection under changed future observations.
            subprocess.run([args.dotnet,str(args.dll.resolve()),'--fixtures',str(FIXTURES),'--output',str(temp),
                            '--observation-mode','oracle','--check-causal-prefix'],check=True,timeout=240)
            cases=summarize(temp)
        report={'schema':1,'sourceCommit':args.source_commit,'observationMode':'oracle',
                'causalPrefixCheck':'passed','cases':cases}
        differences=[]
        if not args.record:
            before=read(args.baseline)
            if before['schema']!=1: raise ReplayError('unknown VPR baseline schema')
            differences=compare_vpr(before['cases'],cases);report['baselineCommit']=before['sourceCommit'];report['differences']=differences
        args.report.parent.mkdir(parents=True,exist_ok=True);args.report.write_text(json.dumps(report,indent=2,sort_keys=True)+'\n',encoding='utf-8')
        for diff in differences: print(diff,file=sys.stderr)
        print(f'{len(cases)} VPR timelines; {len(differences)} differences; {"recorded, not approved" if args.record else "FAIL" if differences else "PASS"}')
        return int(bool(differences))
    except (ReplayError,OSError,ValueError,KeyError,TypeError,subprocess.SubprocessError) as exc:
        print(f'VPR gate failed: {exc}',file=sys.stderr);return 2

if __name__=='__main__': sys.exit(main())
