import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0,str(Path(__file__).resolve().parents[2]/"SyncTrackingCheck"))
from verify_observation_contract import parse_output,compare_trace,expected_map,verify_sources,sha
from make_observation_oracle import rewrite

class TestObservationContract(unittest.TestCase):
    def line(self,job, n=600000,m=0,verdict="DIAG"):
        return f"ROWS {job} random={n} historical={m}\n{verdict} {job} tracker subset trace "+("A"*64)+"\n"

    def test_exact_inventory(self):
        self.assertEqual(set(parse_output(self.line("SAM")+self.line("VPR"),("SAM","VPR"),600000,0,"DIAG")),{"SAM","VPR"})

    def test_missing_duplicate_extra_jobs_fail(self):
        good=self.line("SAM")+self.line("VPR")
        for corrupted in (self.line("SAM"),good+self.line("SAM"),good+self.line("MCH")):
            with self.assertRaises(RuntimeError):
                parse_output(corrupted,("SAM","VPR"),600000,0,"DIAG")

    def test_wrong_count_or_verdict_fails(self):
        for corrupted in (self.line("SAM",599999),self.line("SAM",verdict="PASS")):
            with self.assertRaises(RuntimeError):
                parse_output(corrupted,("SAM",),600000,0,"DIAG")

    def test_raw_row_coverage(self):
        with tempfile.TemporaryDirectory() as d:
            a,b=Path(d)/"a",Path(d)/"b"
            good=b"r0.0 a\nr0.1 b\n"
            a.write_bytes(good);b.write_bytes(good)
            self.assertEqual(compare_trace(a,b,2,2)["rows"],2)
            for bad in (b"r0.0 a\n",good+b"r1.0 c\n",b"r0.0 a\nr0.1 x\n",b"r0.0 a\nr0.0 b\n"):
                b.write_bytes(bad)
                with self.assertRaises(RuntimeError):
                    compare_trace(a,b,2,2)
            b.write_bytes(b"r0.0 a\nr0.1 x\n")
            self.assertEqual(compare_trace(a,b,2,2,expected_differences=1)["differences"],1)
            with self.assertRaises(RuntimeError):
                compare_trace(a,b,2,2,expected_differences=2)
            a.write_bytes(b"r0.0 a\n");b.write_bytes(b"r0.0 a\n")
            with self.assertRaises(RuntimeError):
                compare_trace(a,b,2,2)

    def test_source_hash_inventory_pinned(self):
        source={Path("example.cs"):b"exact"}
        check={"example.cs":sha(b"exact").lower()}
        self.assertEqual(verify_sources(source,check,"test"),check)
        with self.assertRaises(RuntimeError):
            verify_sources(source,{},"test")
        with self.assertRaises(RuntimeError):
            verify_sources(source,{"example.cs":sha(b"wrong").lower()},"test")

    def test_frozen_expected_inventory(self):
        good="".join(j+" "+("A"*64)+"\n" for j in ("MCH","SAM","VPR","BLM"))
        self.assertEqual(len(expected_map(good.encode())),4)
        with self.assertRaises(RuntimeError):
            expected_map((good+"SAM "+("A"*64)+"\n").encode())
        with self.assertRaises(RuntimeError):
            expected_map(b"")

    def test_generator_exact_rewrite_rejects_missing_anchor(self):
        with self.assertRaises(RuntimeError):
            rewrite("class Changed {}","SAM",3)

if __name__=="__main__":
    unittest.main()
