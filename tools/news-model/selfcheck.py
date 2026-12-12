"""Self-check of the pure helpers of prep.py, build_job.py and paths.py on made-up inputs. Needs no data, model or GPU.
usage: python -I selfcheck.py   -> "selfcheck OK" or an AssertionError"""
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_job, event_balance, paths, prep


def check_event_dev_hash():
    import hashlib
    import subprocess
    import tempfile
    from pathlib import Path

    with tempfile.TemporaryDirectory() as scratch:
        root = Path(scratch)
        start = root / "start"
        start.mkdir()
        (start / "config.json").write_text('{"id2label":{"0":"Arrest"}}', encoding="utf-8")
        (start / "model.safetensors").touch()
        row = {"doc": "d", "mention": "x", "sentence": "x", "labels": ["Arrest"]}
        build_job.write(root / "ev-train.jsonl", [row] * 5)
        build_job.write(root / "ev-dev.jsonl", [row])
        ref = hashlib.sha256((root / "ev-dev.jsonl").read_bytes()).hexdigest()
        parent = root / "parent" / "data"
        parent.mkdir(parents=True)
        (parent / "ev-train.jsonl").write_bytes((root / "ev-train.jsonl").read_bytes())
        changed = json.dumps({**row, "labels": []}).encode() + b"\r\n"
        (parent / "ev-dev.jsonl").write_bytes(changed)
        other = hashlib.sha256(changed).hexdigest()

        # Run the builder with a synthetic reference and stand in only for its final tokenizer check.
        driver = """import sys, types
sys.path.insert(0, sys.argv.pop(1))
import build_job
build_job.REFERENCE_DEV_SHA256 = sys.argv.pop(1)
sys.modules['train_ev'] = types.SimpleNamespace(load=lambda *a, **kw: [([1], 1, ['Arrest'])])
build_job.main()
"""
        def build(name, *options):
            return subprocess.run([sys.executable, "-I", "-c", driver, str(build_job.HERE), ref,
                                   "ev", name, "--start", str(start), "--rows", str(root), *options],
                                  env={**os.environ, "AML_COLAB_HOME": scratch, "AML_TRAIN": scratch},
                                  capture_output=True, text=True)

        def check_built(name, digest, different):
            manifest = json.loads((root / ("job" + name) / "job.json").read_bytes())
            assert manifest["sha256"]["data/ev-dev.jsonl"] == digest
            assert manifest["dev_rows_differ_from_reference"] is different

        assert build("reference").returncode == 0
        check_built("reference", ref, False)
        for expected, options in [(ref, []), ("0" * 64, ["--dev-rows-sha256", "0" * 64])]:
            failed = build("changed", "--parent", str(parent.parent), *options)
            assert failed.returncode != 0 and not (root / "jobchanged").exists()
            assert failed.stdout == "" and failed.stderr.splitlines() == [
                f"Dev rows SHA-256: expected {expected[:16]}, got {other[:16]}"]
        assert build("changed", "--parent", str(parent.parent), "--dev-rows-sha256", other).returncode == 0
        check_built("changed", other, True)
        # A matching prefix cannot authorize a different round revision.
        same_prefix = ref[:-1] + ("1" if ref.endswith("0") else "0")
        assert build("round", "--dev-rows-sha256", same_prefix).returncode != 0
        assert not (root / "jobround").exists()


check_event_dev_hash()


def check_gold_reading_fold():
    """A Core fragment hash, raw source and raw/folded annotations meet at the same written name."""
    import hashlib
    import subprocess
    import tempfile
    from pathlib import Path

    with tempfile.TemporaryDirectory() as scratch:
        root = Path(scratch)
        labels = root / "labels/v10/ver"
        press = root / "press"
        split = root / "data-dev2"
        for directory in (labels, press, split):
            directory.mkdir(parents=True)
        docs = ["one", "two", "alias", "identical"]
        (split / "split.json").write_text(json.dumps({"dev": docs}))
        raw = "\uff21\uf900\uff0c\ufa6c"
        folded = "A\u8c48\uff0c\ufa6c"  # punctuation and an ideograph mapping outside the BMP stay
        rows = []
        for doc in docs:
            (press / (doc + ".main.txt")).write_text(raw + "x", encoding="utf8")
            people = [{"id": "p1", "mentions": [raw + "x"]}]
            if doc != "one":
                people.append({"id": "p2", "mentions": [(raw if doc == "identical" else folded) + "x"]})
            event = {"persons": [p["id"] for p in people], "orgs": [], "type": "Arrest", "certainty": "Stated"}
            (labels / (doc + ".json")).write_text(json.dumps({"persons": people, "events": [event]}))
            digest = hashlib.sha256((doc + "\0x:" + folded).encode()).hexdigest()
            party = "p2" if doc in ("alias", "identical") else "x:" + digest
            rows.append(f"{doc}\t{party}\tArrest\t1\t0\t\n")
        dump = root / "pred.tsv"
        dump.write_text("".join(rows))
        script = Path(__file__).with_name("gold_merge.py")
        result = subprocess.run([sys.executable, "-I", "-X", "utf8", script, "dev2", dump],
                                env=dict(os.environ, AML_DATA=scratch, AML_TRAIN=scratch),
                                check=True, capture_output=True, text=True)
        lines = result.stdout.splitlines()
        for line, counts in zip(lines[:3], [(2, 2, 5), (3, 1, 4), (3, 1, 3)], strict=True):
            tp, fp, fn = counts
            assert line.endswith(f"(tp {tp} fp {fp} of which unlabelled names {fp}, fn {fn})"), line
        assert len(lines) == 4


check_gold_reading_fold()

case_rows = [{"doc": "a", "caseonly": True, "labels": ["Arrest", "Referral"]},
             {"doc": "a", "caseonly": True, "labels": ["Investigation"]}]
balance = event_balance.summarize(case_rows, {"Arrest", "Investigation", "Referral"})["case_only"]
assert balance["documents"] == 1 and balance["positive_rows"] == 2 and "Arrest" not in balance["labels"]
association = {"left": "Investigation", "right": "Referral", "known_rows": 2, "joint_rows": 0, "phi": -1}
assert balance["associations"] == [association]
partial = {"doc": "b", "caseonly": True, "labels": ["Referral"], "unknown_heads": ["Investigation"]}
masked = event_balance.summarize([*case_rows, partial], {"Arrest", "Investigation", "Referral"})["case_only"]
assert masked["associations"] == [association] and masked["labels"]["Investigation"]["known_rows"] == 2

# prep.normalise: NFKC per character, one to one (a character whose NFKC form is longer stays as it is)
assert prep.normalise("ＡＢ１２！？；") == "AB12!?;"
assert prep.normalise("㍿") == "㍿" and len(prep.normalise("陳志明㍿")) == 4
# prep.occurrences: every start, overlaps included; an empty needle yields nothing
assert list(prep.occurrences("陳志明與陳志明", "陳志明")) == [(0, 3), (4, 7)]
assert list(prep.occurrences("aaa", "aa")) == [(0, 2), (1, 3)] and list(prep.occurrences("abc", "")) == []
# prep.sentences: split after 。！？； and at line ends, blank pieces dropped
t = "陳志明被起訴。李小四被逮捕！\n\n共犯？"
assert [t[s:e] for s, e in prep.sentences(t)] == ["陳志明被起訴。", "李小四被逮捕！", "共犯？"]
# prep.event_label: type, with "-certainty" unless Stated
assert prep.event_label({"type": "Indictment", "certainty": "Stated"}) == "Indictment"
assert prep.event_label({"type": "Conviction", "certainty": "Negated"}) == "Conviction-Negated"
# prep.GROUP (NewsModelReading.Group): 等N人 / 等人 names a group; 平等, 相等 do not
assert prep.GROUP.search("陳志明等3人") and prep.GROUP.search("李小四等人") and prep.GROUP.search("陳志明等共五名被告")
assert not prep.GROUP.search("平等人權") and not prep.GROUP.search("相等人數")
# prep.event_rows: the rows of the party whose sentence span holds the trigger, at every verbatim repeat of the sentence
raw = "甲被起訴。乙被起訴。甲被起訴。"
rows = {("P1", 0): {"span": (0, 5)}, ("P1", 10): {"span": (10, 15)}, ("P2", 5): {"span": (5, 10)}}
assert prep.event_rows(raw, "甲被起訴。", "起訴", "P1", rows) == {("P1", 0), ("P1", 10)}
assert prep.event_rows(raw, "甲被起訴。", None, "P2", rows) == set()

# Shared gold applies to each named party, including the prior label, and leaves bystanders alone.
shared = "A and B appeared."
rows = {(party, 0): {"span": (0, len(shared)), "labels": set()} for party in ("A", "B", "C")}
prep.label_event_rows(shared, rows, [{"sentence": shared, "trigger": "appeared", "persons": ["A"], "orgs": ["B"],
                                      "type": "Questioning", "certainty": "Stated", "prior": True}], {})
assert [row["labels"] for row in rows.values()] == [{"Questioning", "prior"}, {"Questioning", "prior"}, set()]

# build_job.base_rows: case-only rows out, labels cut to the start model's set, other fields kept
lines = [json.dumps(r, ensure_ascii=False) for r in (
    {"doc": "d1", "mention": "陳志明", "sentence": "陳志明被起訴。", "labels": ["Indictment", "Unknown"]},
    {"doc": "d1", "mention": "李小四", "sentence": "陳志明被起訴。", "labels": [], "caseonly": True},
    {"doc": "d2", "mention": "李小四", "sentence": "李小四被逮捕。", "labels": ["prior"]})]
got = build_job.base_rows(lines, {"Indictment", "Arrest"})
assert [r["labels"] for r in got] == [["Indictment"], []] and [r["doc"] for r in got] == ["d1", "d2"]
assert build_job.base_rows(lines, {"Indictment", "Arrest"}, case_only=True) == [json.loads(lines[1])]

# The paired C# NewsModelReadingTests fixture reads the referral for both people and the seizure only for the group.
forms = {"P1": "王大明", "P2": "陳小華"}
for sentence, group in [("警方將王大明等2人移送偵辦。", True), ("警方將王大明移送偵辦。", False)]:
    direct = {"mention": forms["P1"], "span": (0, len(sentence)), "labels": {"Referral"}}
    rows = {("P1", 0): direct}
    prep.add_whole_questions(rows, forms, forms, 0, len(sentence), sentence, True)
    assert rows[("P1", 0)] is direct and set(rows) == {("P1", 0), ("P2", 0)}
    other = rows[("P2", 0)]
    assert other["mention"] == forms["P2"] and other["group"] == group and other["caseonly"] != group
# build_job.check_added: exactly the four keys, the mention inside the sentence, known labels only
ok = {"doc": "s1", "mention": "陳志明", "sentence": "陳志明被判有罪。", "labels": ["Conviction"]}
assert build_job.check_added(dict(ok), {"Conviction"}) == ok
for bad in ({**ok, "mention": "李小四"}, {**ok, "labels": ["Acquittal"]}, {**ok, "caseonly": True}):
    try: build_job.check_added(bad, {"Conviction"}); raise SystemExit("check_added accepted a bad row")
    except AssertionError: pass

# paths: r12 is r11 plus v12/ver before the dev corrections, which rank last in both
r11, r12 = paths.ROUND_LABELS["r11"], paths.ROUND_LABELS["r12"]
assert r12[:-2] == r11[:-1] and r12[-2].endswith("v12/ver/") and r11[-1] == r12[-1] and r11[-1].endswith("review-current/fix/")
assert paths.round_dir("r11").endswith("data-r11/") and all(d.endswith("/") for d in r12)
# Packaging preserves the explicit unknowns and rejects ambiguous or unsupervised rows.
from event_supervision import entity_mask_draws, inspect_supervision
import random
random.seed(3)
unrestricted = entity_mask_draws([1, 0, 2])
state_after_draws = random.getstate()
random.seed(3)
assert entity_mask_draws([1, 0, 2], [True, False, True]) == [False, unrestricted[1], unrestricted[2]]
assert unrestricted == [True, False, True] and random.getstate() == state_after_draws
heads = ["Investigation", "Referral", "Search"]
ordinary = {"doc": "d", "mention": "x", "sentence": "xy", "labels": ["Investigation"], "unknown_heads": ["Search"]}
partial_case = {**ordinary, "caseonly": True, "unknown_heads": ["Referral"]}
assert build_job.base_rows([json.dumps(ordinary)], set(heads)) == [ordinary]
flags, unknown, proof = inspect_supervision([ordinary, partial_case], heads)
assert flags == [False, True] and unknown == {0: [2], 1: [1]}
assert proof["rows"] == 2 and proof["cells"] == 2
assert inspect_supervision([{**ordinary, "doc": "other"}, partial_case], heads)[2] != proof
for patch in ({"unknown_heads": []}, {"unknown_heads": "Search"}, {"unknown_heads": ["typo"]},
              {"unknown_heads": ["Search", "Search"]}, {"unknown_heads": ["Investigation"]},
              {"labels": ["typo"]}, {"labels": [], "unknown_heads": heads},
              {"caseonly": True}, {"caseonly": True, "labels": [], "unknown_heads": heads[:2]}):
    try: inspect_supervision([{**ordinary, **patch}], heads)
    except ValueError: pass
    else: raise AssertionError("invalid event supervision accepted")
try: build_job.base_rows([json.dumps(ordinary)], set(heads), training=False)
except ValueError: pass
else: raise AssertionError("masked dev input accepted")
if "--training-loss" in sys.argv:
    # Optional CPU check from a prepared job directory (train_ev loads the job tokenizer).
    import torch
    from train_ev_reviewed import training_loss, verify_supervision
    from pathlib import Path
    import hashlib, tempfile
    with tempfile.TemporaryDirectory() as scratch:
        f = Path(scratch) / "rows"; f.write_bytes(b"fixture")
        job = {"unknown_head_supervision": proof, "case_only_train_rows": 1,
               "sha256": {"data/ev-train.jsonl": hashlib.sha256(f.read_bytes()).hexdigest()}}
        verify_supervision(job, flags, proof, f)
        for change in ({"unknown_head_supervision": None}, {"sha256": {}}, {"case_only_train_rows": 0}):
            try: verify_supervision({**job, **change}, flags, proof, f)
            except ValueError: pass
            else: raise AssertionError("mismatched job accepted")
    logits = torch.zeros((2, 3), requires_grad=True)
    targets = torch.zeros_like(logits)
    targets[1, 0] = 1
    training_loss(logits, targets, torch.tensor([False, True]), torch.tensor([True, True, False])).backward()
    torch.testing.assert_close(logits.grad, torch.tensor([[.1, .1, .1], [-.1, .1, 0.]]))
    # Logits on both unknown cells are NaN: BCE must never even evaluate those positions.
    logits = torch.tensor([[0., 0., float("nan")], [0., float("nan"), 0.]], requires_grad=True)
    targets = torch.tensor([[1., 0., 0.], [1., 0., 0.]])
    unknown_cells = torch.tensor([[False, False, True], [False, True, False]])
    loss = training_loss(logits, targets, torch.tensor(flags), torch.tensor([True, True, False]), unknown_cells)
    assert torch.isfinite(loss)
    loss.backward()
    torch.testing.assert_close(logits.grad, torch.tensor([[-1/6, 1/6, 0.], [-1/6, 0., 0.]]))
    torch.testing.assert_close(training_loss(logits[:1], targets[:1], None, None, unknown_cells[:1]),
                               torch.tensor(2.).log())
    clean = torch.zeros_like(targets)
    torch.testing.assert_close(training_loss(clean, targets, None, None),
                               torch.nn.functional.binary_cross_entropy_with_logits(clean, targets))
def check_profile_gate():
    from pathlib import Path
    from tempfile import TemporaryDirectory
    from score_role_event import profile_counts

    # The second alias's event belongs to the Profile group. Keep event and
    # prior marker as separate labels, and reject exact equality at the gate.
    typed = [f"Event{i}" for i in range(18)]
    gold = {("doc", "p2", "Suspect", event) for event in typed}
    gold.add(("doc", "p2", "Suspect", "prior"))
    parties = {("doc", "p1"), ("doc", "p2")}
    emitted = ",".join(typed + ["prior", "extra"])
    with TemporaryDirectory() as folder:
        path = Path(folder) / "profile.tsv"
        row = f"doc\tp1\t1\t0\t0\t\t{emitted}\tp1,p2\n#\tdoc\t1\n"
        path.write_text(row, encoding="utf-8")
        assert profile_counts(path, gold, parties, {"doc"}) == dict(
            persons=1, passes_gate=True, tp=19, fp=1, fn=0, f1=38 / 39
        )
        undecided = {("doc", "p1", "Suspect", label) for label in ("prior", "extra", "absent")}
        assert profile_counts(path, gold, parties, {"doc"}, undecided) == dict(
            persons=1, passes_gate=True, tp=19, fp=0, fn=0, f1=1.0
        )
        path.write_text(row.replace(",extra", ",extra,second"), encoding="utf-8")
        assert profile_counts(path, gold, parties, {"doc"}) == dict(
            persons=1, passes_gate=False, tp=19, fp=2, fn=0, f1=0.95
        )
        path.write_text("#\tdoc\t1\n", encoding="utf-8")
        try:
            profile_counts(path, gold, parties, {"doc"})
        except ValueError as error:
            assert str(error) == "Incomplete Profile-person dump or unexpected split"
        else:
            raise AssertionError("Dropped Profile-person row was accepted")


def check_undetermined_reference():
    from pathlib import Path
    from tempfile import TemporaryDirectory
    from score_role_event import reference

    events = [
        dict(persons=["p1"], orgs=[], type=kind, certainty="Stated",
             prior=is_prior, undetermined=uncertain)
        for kind, is_prior, uncertain in [
            ("Arrest", False, True),
            ("Arrest", False, False),
            ("Search", False, True),
            ("Conviction", True, True),
            ("Bail", True, False),
        ]
    ]
    label = dict(persons=[dict(id="p1", party="Suspect")], orgs=[], events=events)
    with TemporaryDirectory() as folder:
        root = Path(folder)
        (root / "doc.json").write_text(json.dumps(label), encoding="utf8")
        gold, history, markers, _, undecided = reference({"doc"}, root, ["."])
        key = ("doc", "p1", "Suspect")
        assert gold == {(*key, event) for event in ("Arrest", "Bail", "prior")}
        assert history == {(*key, "Bail")}
        assert markers == {(*key, "prior")}
        assert undecided == {(*key, event) for event in ("Search", "Conviction")}


check_profile_gate()
check_undetermined_reference()
print("selfcheck OK")
