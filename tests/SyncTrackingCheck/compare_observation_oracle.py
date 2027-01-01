from pathlib import Path
from collections import Counter,defaultdict
import argparse
import json
from itertools import zip_longest
from contextlib import ExitStack
from hashlib import sha256

fields=["active","expected","anchorActive","activeAnchorJobs","expectedAnchorJobs","shortest","expectedNames","territory","wasCombat","bossEncounter","completed","bank","dungeonLog","observed","learned","anchorWorthy","log"]
def parts(line):
    ident,state=line.rstrip("\n").split(" ",1)
    result=state.split("|")
    fixed={k:v for k,v in zip(fields[:13],result[:13])}
    for x in result[13:]:
        key,value=x.split("=",1)
        fixed[key]=value
    return ident, fixed

def compare(root):
    stage_names=["C0","C1","C2","C3","Candidate"]
    report={}
    for job in ("SAM","VPR"):
        rows=0; original_changed=0
        counters=[Counter() for _ in range(4)]
        metadata=[Counter() for _ in range(4)]
        metadata_all=Counter()
        field_counters=[Counter() for _ in range(4)]
        patterns=Counter()
        examples=defaultdict(list)
        initial_compare=sha256(); old_candidate_compare=sha256(); new_candidate_compare=sha256()
        baseline_mismatch=0; previous_candidate_mismatch=0
        with ExitStack() as stack:
            fs=[stack.enter_context((root/f"oracle-{name}"/f"{job}.trace").open(encoding="utf-8")) for name in stage_names]
            original=stack.enter_context((root/"tracker-baseline"/f"{job}.trace").open(encoding="utf-8"))
            previous=stack.enter_context((root/"tracker-candidate"/f"{job}.trace").open(encoding="utf-8"))
            for row in zip_longest(*fs):
                if any(x is None for x in row): raise ValueError("unequal oracle row counts")
                rows+=1
                first,labels=row[0].rstrip("\n").split(" ||META ")
                states=[first+"\n",*row[1:]]
                labels=labels.split(",")
                initial_compare.update(states[0].encode());old_candidate_compare.update((prev:=previous.readline()).encode()); new_candidate_compare.update(states[-1].encode())
                baseline_mismatch+=states[0]!=original.readline()
                previous_candidate_mismatch+=states[-1]!=prev
                ids=[s.split(" ",1)[0] for s in states]
                if len(set(ids))!=1: raise ValueError(f"row identity mismatch {ids}")
                metadata_all.update(labels)
                original_changed+=states[0]!=states[-1]
                changes=[]
                for k in range(4):
                    a,b=states[k:k+2]
                    different=a!=b
                    changes.append(str(int(different)))
                    if not different: continue
                    counters[k]["rows"]+=1;metadata[k].update(labels)
                    _,A=parts(a);_,B=parts(b)
                    delta={f:[A.get(f),B.get(f)] for f in A.keys()|B.keys() if A.get(f)!=B.get(f)}
                    field_counters[k].update(delta.keys())
                    if len(examples[str(k)])<10:
                        examples[str(k)].append({"id":ids[0],"labels":labels,"delta":delta})
                patterns["".join(changes)]+=1
        report[job]={"rows":rows,"baseline_annotated_stripped_mismatches":baseline_mismatch,"previous_candidate_mismatches":previous_candidate_mismatch,
            "old_to_new_changed":original_changed,"adjacent_differences":[{"from":a,"to":b,"counts":dict(counters[k]),"fields":dict(field_counters[k]),"metadata":dict(metadata[k]),"examples":examples[str(k)]} for k,(a,b) in enumerate(zip(stage_names,stage_names[1:]))],
            "step_change_bit_patterns":dict(patterns),"all_metadata":dict(metadata_all),"hash_baseline_random":initial_compare.hexdigest(),"hash_previous_candidate_random":old_candidate_compare.hexdigest(),"hash_final_candidate_random":new_candidate_compare.hexdigest()}
    return report
if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("root",type=Path)
    p.add_argument("--verify",action="store_true",help="Fail on unexplained tracker deltas; does not replace the frozen default gate.")
    a=p.parse_args()
    r=compare(a.root)
    print(json.dumps(r,indent=2,sort_keys=True))
    if a.verify:
        if set(r)!={"SAM","VPR"} or not all(v["rows"]==600000 and v["baseline_annotated_stripped_mismatches"]==0
                   and v["previous_candidate_mismatches"]==0
                   and not v["adjacent_differences"][-1]["counts"]
                   for v in r.values()):
            raise RuntimeError("An observation delta remains unexplained")
