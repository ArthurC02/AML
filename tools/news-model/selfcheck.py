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
# prep.GROUP (EventQuestions.Group): 等N人 / 等人 names a group; 平等, 相等 do not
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


def check_owner_probe():
    from fractions import Fraction
    from itertools import product
    from owner_probe import _ceiling, owner_probe

    people = {("d", p) for p in "abcd"}
    shared = {("d", p, "Investigation") for p in "abc"}
    arrest = ("d", "a", "Arrest")
    bail = ("d", "b", "Bail")
    prior = ("d", "c", "prior")
    other = ("d", "c", "Arrest")
    missing = ("d", "d", "Arrest")
    predicted = shared | {arrest, prior}
    gold = shared | {arrest, other, missing, prior, bail}
    result = owner_probe(people, predicted, gold, {arrest, ("d", "b", "Arrest")})
    # Only a and b have the same nonempty other steps and prior status.
    # b's gain is ignored, a's definite evidence wins, c and d cannot borrow the act.
    assert result["ignored_additions"] == 1 and result["ignored_removals"] == 0
    assert result["add_only"] == result["baseline"] == dict(tp=5, fp=0, fn=3, f1=10/13, passes_gate=False)
    assert result["remove_only"] == dict(tp=4, fp=0, fn=4, f1=2/3, passes_gate=False)
    # Bail was never emitted. The individual oracle can restore both missing arrests only.
    assert result["oracle"]["individual"] == dict(
        tp=7, fp=0, fn=1, f1=14/15, passes_gate=False, mixed_groups=0, mixed_keys=0)
    # Same output for b and c on the masked type until prior status splits the group.
    result = owner_probe(people, predicted, gold, set())
    assert result["oracle"]["steps"]["mixed_keys"] == 2
    assert result["oracle"]["steps_prior"]["mixed_keys"] == 0
    assert result["add_only"]["fp"] == 1
    # An unresolved raw emission still supplies a retrieval signal. No cross-document borrowing.
    extra = {("e", "a", "Investigation")}
    result = owner_probe(people | {("e", "a")}, predicted | extra,
                         (gold - {arrest}) | extra | {("d", "b", "Arrest"), ("e", "a", "Arrest")}, {arrest})
    assert result["add_only"]["tp"] == result["baseline"]["tp"] + 1
    assert result["ignored_removals"] == 1
    assert owner_probe(set(), set(), set(), set())["oracle"]["steps"]["f1"] is None

    # Exhaustively compare with every subset on small mixed, tied and pure groups.
    for groups in product([(0, 2), (1, 3), (1, 2), (2, 2)], repeat=3):
        total = 2 + sum(n for n, _ in groups)
        best = Fraction()
        for keep in product([False, True], repeat=3):
            tp = 1 + sum(n for on, (n, _) in zip(keep, groups) if on)
            emitted = 2 + sum(size for on, (_, size) in zip(keep, groups) if on)
            best = max(best, Fraction(2 * tp, total + emitted))
        assert _ceiling({0, -1}, set(range(total)), groups)["f1"] == float(best)


def check_owner_hybrid():
    from owner_hybrid import ARMS, WORDS, additions, choose, questions, reference_digest, score_arm
    # A moved missed key can leave baseline counts unchanged.
    assert reference_digest({1, 2}, {3}) != reference_digest({1, 4}, {3})
    assert reference_digest({1, 2}, {3}) != reference_digest({1, 2}, {4})
    # A tie in the lexical arm must leave the dense ranking intact.
    scores = {0: .4, 1: .2, 2: .1}
    assert choose(scores, dict.fromkeys(scores, 0), {0: .1, 1: .3, 2: .2}) == dict(
        score=0, keyword=0, dense=1, hybrid=1)
    # The second in both lists beats either first with a fourth place.
    assert choose(dict.fromkeys(range(4), 0), dict(enumerate([4, 3, 2, 1])),
                  dict(enumerate([1, 3, 2, 4])))['hybrid'] == 1
    q = dict(a=2, b=4, scores=dict.fromkeys(WORDS, .39))
    t = dict(a=[2], len=2, scores=dict.fromkeys(WORDS, .4))
    entity = dict(forms=[dict(a=[2], len=1, primary=True)], qs=[q],
                  tables=[t, dict(t, a=[2, 4], scores=dict.fromkeys(WORDS, .9))])
    assert questions("😀甲乙甲乙", dict(e=[entity])) == ("甲", {(1, 3): t["scores"]})
    assert questions("甲", dict(e=[])) == ("", {})
    found = additions([("d", "a", [])], [{"Arrest": {x: [0, 1, .4] for x in ARMS},
                                          "Bail": {x: [0, 1, .399] for x in ARMS}}])
    assert all(found[x] == {("d", "a", "Arrest")} for x in ARMS)
    # Keep every old prediction. A known answer overrides an unresolved mention.
    assert score_arm({1, 2}, {1, 3}, {2, 4}, {2, 4, 5}) == dict(
        tp=2, fp=2, fn=0, f1=2/3, added_tp=1, added_fp=1, ignored=1)


def check_owner_context():
    from owner_context import nearest, mentions, payload, prepare, unique_sentences, variants
    from owner_audit import located
    assert located("甲。乙 丙。", "乙丙。", "丙") == (4, 5)
    assert located("甲。甲。", "甲。", "甲") is None
    assert located("甲甲。", "甲甲。", "甲") is None
    assert unique_sentences("甲及甲乙", "甲", {(0, 1)}, [(0, 4)]) == []
    assert payload(["a", "b"]) != payload(["b", "a"])
    from owner_hybrid import WORDS
    assert nearest((4, 6), [(7, 8), (4, 8), (2, 3)]) == (2, 3)
    assert nearest((4, 6), [(2, 5)]) is None
    text = "😀甲乙。事。"
    q = dict(a=5, b=7, scores=dict.fromkeys(WORDS, .4))
    def line(length):
        form = dict(a=[2], len=length, primary=True)
        return dict(e=[dict(forms=[form], qs=[q], tables=[])], s=[[0, 5], [5, 7]])
    assert mentions(text, line(1)) == ({(1, 2)}, [(0, 4), (4, 6)])
    trace = dict(roster=[("d", "p", [])], lines=[line(1)])
    inputs = {"dev": ({"d": text}, trace, None, [])}
    row = {"Arrest": {k: [4, 6, .4] for k in ("hybrid", "score")}}
    ranks = {"dev": dict(inputs=[], hits=[row])}
    requests, plan = prepare(inputs, ranks)
    assert [r[1] for r in requests] == ["事。", "😀甲乙。", "😀甲乙。\n事。", "事。\n😀甲乙。"]
    def select(bits):
        return variants([row], plan["dev"], bits, "hybrid")
    assert select("1011")["confirmed"] == {(0, "Arrest")}
    assert not select("1111")["controlled"]
    assert not select("1010")["controlled"]
    assert not select("10-1")["eligible"]
    assert select("0011")["controlled"] == {(0, "Arrest")}
    row["Arrest"]["hybrid"][2] = .399
    below = select("1011")
    assert below["controlled"] == {(0, "Arrest")} and not below["confirmed"]
    row["Arrest"]["hybrid"][2] = .4
    # The shorter spelling lies inside another Profile's form.
    trace["roster"].append(("d", "q", []))
    trace["lines"].append(line(2))
    ranks["dev"]["hits"].append(row)
    assert not prepare(inputs, ranks)[0]


def check_frontier():
    from owner_audit import frontier, gate_gap
    # Equality fails. Removing one false alarm or recovering one miss is sufficient.
    assert gate_gap(19, 1, 1) == dict(remove_fp=1, recover_fn=1)
    assert gate_gap(20, 1, 1) == dict(remove_fp=0, recover_fn=0)
    assert gate_gap(1, 0, 2) == dict(remove_fp=None, recover_fn=2)
    assert gate_gap(1, 2, 0) == dict(remove_fp=2, recover_fn=None)
    a, b, c, d, e, f, u = [("doc", i, "step") for i in range(7)]
    other = ("doc", 0, "prior")
    arms = dict(hybrid={a, b, c, u}, score={a, b, c, d, u})
    arms.update({"hybrid.confirmed": {b}, "score.confirmed": {b, d}})
    result = frontier(arms, {a, b, d, e, other}, {a, f}, {u}, {"step"})
    assert [result[k] for k in ("hybrid_only", "common", "confirmed_only")] == [[0, 1], [1, 0], [1, 0]]
    assert result["combined"] == dict(tp=3, fp=2, fn=2, f1=.6)
    assert result["new_after_confirming_both"] == [0, 0]
    assert result["oracle_floor"]["tp"] == 3 and result["oracle_floor"]["fp"] == 1
    assert result["oracle_seven"]["tp"] == 4 and result["oracle_seven"]["fn"] == 1


def check_local_contrast():
    from owner_local import windows, contrasts, combine, prepare
    from owner_hybrid import WORDS
    forms = [(0, 2, 0), (3, 5, 1)]
    def found(body, positions):
        return list(windows(body, (0, len(body)), positions))
    assert [w['kind'] for w in found("甲乙不起訴，停止羈押", forms[:1])] == ["NonIndictment", "Bail"]
    assert found("甲乙，丙丁遭搜索", forms)[0]['names'] == {1: "丙丁"}
    assert not found("甲乙，搜索", forms[:1])[0]['direct']
    assert not found("甲乙；搜索", forms[:1])[0]['names']
    assert not found("甲乙遭搜索", [(0, 2, 0), (0, 1, 1)])[0]['names']
    assert 0 not in found("甲乙及甲乙丙遭搜索", [(0, 2, 0), (3, 5, 0), (3, 6, 1)])[0]["names"]
    assert not found("甲乙等人遭搜索", forms[:1])[0]['sole']
    # Candidate with a competing explicit subject on every supporting span.
    roster = [("d", "a", []), ("d", "b", [])]
    def line(i):
        q = dict(a=0, b=8, labels=["Search"], scores=dict.fromkeys(WORDS, 0))
        e = dict(forms=[dict(a=[i], len=2, primary=True)], qs=[q], tables=[])
        return dict(s=[[0, 8]], e=[e])
    trace = dict(roster=roster, lines=[line(0), line(3)])
    requests, plan = prepare({"dev": ({"d": "甲乙，丙丁遭搜索"}, trace, None, [])}, ["Search"])
    assert list(requests) == [("甲乙", "甲乙，丙丁遭搜索", "Search"), ("甲乙", "甲乙，丙丁遭", "Search"),
                              ("丙丁", "丙丁遭搜索", "Search"), ("丙丁", "丙丁遭", "Search"),
                              ("甲乙", "丙丁遭搜索", "Search")]
    a, b = ("d", "a", "Search"), ("d", "b", "Search")
    signals = contrasts(roster, plan["dev"], "00100")
    assert signals[:4] == ({b}, {b}, {b}, {a})
    for bits in ("110", "101", "10-", "000"):
        assert not contrasts(roster, plan["dev"], "00" + bits)[3]
    assert combine({a}, set(), signals)["both"] == {b}
    neg = ("d", "b", "Search-Negated")
    assert combine({neg}, set(), signals)["both"] == {neg}
    direct = combine(set(), set(), ({b, neg}, {b, neg}, {b}, set(), set()))
    assert direct["direct"] == {b} and not direct["sensitive"]
    from owner_local import bridge, clear
    assert not clear("甲搜索甲甲", (0, 5), (1, 3), "甲甲", 0, [(3, 5, 0)])
    requests = {}
    rows = [dict(bridge=[])]
    def ask(*args):
        return requests.setdefault(args, len(requests))
    bridge("甲乙。情形。通緝。", [(0, 2, 0)], [(0, 3), (3, 6), (6, 9)],
           ["WantedNotice"], rows, ask)
    assert rows[0]["bridge"] == [["WantedNotice", 0, 1, 6, 8]]
    assert list(requests) == [("甲乙", "甲乙。情形。通緝", "WantedNotice"),
                              ("甲乙", "甲乙。情形。", "WantedNotice")]
    from owner_local import other_candidates
    q = dict(whole=True, limited=False, labels=["Bail", "prior", "Search", "Fine-Negated"])
    sole = dict(qs=[q], many=False, anchor=False)
    t = dict(roster=roster[:1], lines=[dict(e=[sole])])
    assert other_candidates(t, set()) == ({a}, {a})
    assert other_candidates(t, {("d", "a", "Search-Negated")}) == (set(), set())
    sole["qs"].append(dict(q, limited=True))
    assert other_candidates(t, set()) == ({a}, set())
    from owner_local import indirect_keys
    sole["tables"] = []
    carried = dict(q, whole=False, explicitForm=False, labels=["Search"])
    sole["qs"] = [carried, dict(carried, whole=True, limited=True)]
    assert indirect_keys(t) == {a}
    for veto in (dict(carried, explicitForm=True), dict(carried, whole=True)):
        sole["qs"] = [carried, veto]
        assert not indirect_keys(t)
    sole["qs"] = [carried]
    sole["tables"] = [dict(labels=["Search"])]
    assert not indirect_keys(t)
    sole.update(qs=[], tables=[])
    assert not indirect_keys(t)
    trace["lines"][0]["e"][0]["tables"].append(dict(labels=["Search"], a=[], len=0))
    assert not prepare({"dev": ({"d": "甲乙，丙丁遭搜索"}, trace, None, [])}, ["Search"])[1]["dev"][0]["rival"]


def check_prior_controls():
    from owner_local import TRIGGER, facts
    from owner_prior import marker_controls, freeze
    body = "甲乙。前案。調查。"
    def tested(spans, other=(), emitted=("prior",)):
        return marker_controls(body, {(0, 2)}, {"prior": set(spans), "Search": set(other)}, emitted, TRIGGER)
    assert not tested([]) and not tested([(6, 9), None])
    assert tested([(0, 3)]) == {"cue", "joint"}
    assert tested([(3, 6)]) == {"named", "joint"}
    assert tested([(0, 3), (3, 6)], [(0, 3)]) == {"joint"}
    assert tested([(6, 9)], [(6, 9)], ("prior", "Search")) == {"named", "cue", "named_or_cue"}
    assert tested([(6, 9)], [(0, 3)], ("prior", "Search")) == {"named", "cue", "joint", "named_or_cue"}
    asked = set()
    line = dict(s=[[0, 5]], e=[dict(forms=[], tables=[], qs=[
        dict(a=0, b=2, labels=[]), dict(a=2, b=5, labels=["prior"])])])
    _, _, support = facts("𠀀前案。", line, asked=asked)
    assert asked == {(0, 1), (1, 4)} and support == {"prior": {(1, 4)}}
    line["e"][0]["tables"].append(dict(labels=["Search"]))
    trace = dict(lines=[line], roster=[("d", "p", [])])
    _, own, _, any_floor = freeze({"d": "𠀀前案。"}, trace, set(), facts, TRIGGER)
    assert own["d", "p"]["Search"] == any_floor["d", "Search"] == {None}


def check_owner_limits():
    from fractions import Fraction
    from itertools import product
    from owner_thresholds import ceiling, bucket, freeze, evidence
    from owner_local import facts
    from owner_hybrid import WORDS

    # All possible reference sets on a small grid. A tie is one indivisible level.
    tiers = {0: {.4: {0, 1}, .2: {2}}, 1: {.8: {3}, .6: {4}}}
    options = [{5} | a | b for a, b in product([set(), {0, 1}, {0, 1, 2}], [set(), {3}, {3, 4}])]
    for mask in range(1, 128):
        gold = {k for k in range(7) if mask & (1 << k)}
        def f1(pred):
            return Fraction(2 * len(pred & gold), len(pred) + len(gold))
        choice = ceiling(gold, {5}, tiers)
        assert choice in options and f1(choice) == max(map(f1, options))
    assert ceiling({0}, set(), {0: {.2: {0, 1}}}) == {0, 1}
    assert [bucket(x) for x in (None, 0, .001, .1, .4)] == ['absent', '0', '0.001', '0.1', '0.4']

    def line(*values):
        qs = [dict(a=2, b=4, scores=dict(dict.fromkeys(WORDS, 0), Bail=v),
                   labels=['Bail'] if v >= .4 else []) for v in values]
        return dict(s=[[0, 4]], e=[dict(forms=[], tables=[], qs=qs)])
    trace = dict(roster=[('d', 'a', []), ('d', 'b', [])], lines=[line(.2, .1), line(.4)])
    blocked = {('d', 'a', 'prior'), ('d', 'b', 'Bail-Negated')}
    scored, peers, groups = freeze({'d': '𠀀交保'}, trace, blocked, facts)
    key = 'd', 'a', 'Bail'
    assert groups['Bail', True, False] == {.2: {key}}
    assert ('Bail', False, False) not in groups
    assert evidence(scored, peers, {key: {(1, 3)}}) == [{'0.2': 1}, {'0.2': 1}, {'lower': 1}]
    assert evidence(scored, peers, {key: {None}}) == [{'0.2': 1}, {'absent': 1}, {}]


def check_spellings():
    from owner_spellings import unique, spellings, challenge, prepare_dev, agreed_mentions, opportunities
    marker = dict(mention="壹貳", labels=["prior", "Bail"])
    duplicate = dict(marker, labels=["Bail", "prior"])
    assert agreed_mentions("壹貳", [marker, duplicate]) == [((0, 2), {"prior", "Bail"})]
    assert not agreed_mentions("壹貳", [marker, dict(marker, labels=["Bail"])])
    assert unique("人人人", "人人") is None
    assert unique("人", "") is None
    assert not spellings("壹貳參", [(0, 2), (1, 3)])
    assert not spellings("壹貳參", [(0, 1), (1, 3)])
    text = "壹貳及參肆伍"
    assert spellings(text, [(0, 2), (3, 6)]) == [text, "甲某及乙某某", "乙某及甲某某"]
    assert spellings("甲某前壹貳及參肆", [(3, 5), (6, 8)])[1] == "甲某前乙某及丙某"

    roster = [('d', 'a', []), ('d', 'b', [])]
    line = lambda i: dict(s=[[0, 6]], e=[dict(forms=[dict(a=[i], len=2)], tables=[],
                            qs=[dict(a=0, b=6, labels=['Bail'])])])
    trace = dict(roster=roster, lines=[line(0), line(3)])
    requests = {}
    plan, support = prepare_dev({'d': text}, trace, lambda m, t: requests.setdefault((m, t), len(requests)))
    assert plan == [((0, 6), [(0, [0, 1, 2]), (1, [3, 4, 5])])]
    a, b = ('d', 'a', 'Bail'), ('d', 'b', 'Bail')
    def read(bits):
        answers = [{'Bail': bit} for bit in bits]
        return challenge(roster, plan, support, answers, {a}, {a})[1]
    bits = [{'Bail': bit} for bit in '100000']
    assert opportunities(roster, plan, bits, {b: {(1, 4)}}, {b}, {a}) == (
        [1, 1, 0, 0], [1, 1, 1, 1], [1, 1, 0, 0], 1)
    assert read('100111')['both'] == {b}
    assert read('100011')['peer'] == {a}
    assert read('100011')['rotated'] == {a, b}
    assert read('100011')['stable'] == {a}
    assert read('10-111')['withdraw'] == {a}
    support[0]['Bail'].add(None)
    assert read('100111')['both'] == {a, b}
    trace['lines'][1]['e'][0]['forms'][0]['a'] = [1]
    assert not prepare_dev({'d': text}, trace, None)[0]


def check_occurrences():
    from owner_occurrences import repeated, comparisons, validate
    body = "甲乙與甲乙"
    members = {0: {(0, 2), (3, 5)}}
    assert list(repeated(body, members)) == [(0, "甲乙")]
    assert not list(repeated(body, {**members, 1: {(1, 2)}}))
    assert not list(repeated(body + "甲乙", members))
    assert not list(repeated("甲甲甲", {0: {(0, 2), (1, 3)}}))
    validate([("甲乙", body)], ["Bail"], ["0 0 0 1"])
    for invalid in ("0 0 1", "0 0 0 2", "0 0 0 10"):
        try:
            validate([("甲乙", body)], ["Bail"], [invalid])
        except ValueError:
            pass
        else:
            raise AssertionError("Invalid occurrence response accepted")
    key = ("d", "p", "Bail")
    def probe(row, existing=None, floor=None):
        base = existing or set()
        return comparisons([("d", "p", [])], [(0, (0, 5), 0)], {0: {"Bail": floor or {(0, 5)}}},
                           ["Bail"], [row], base, base)[0]
    assert probe("0 0 0 1")["selective"] == {key}
    assert not probe("0 1 0 1")["selective"]
    assert not probe("0 0 1 1")["selective"] and probe("0 0 1 1")["single"] == {key}
    other = {("d", "p", "Bail-Negated")}
    assert probe("0 0 1 0", other)["single"] == other
    assert not probe("1 0 0 0", {key})["withdraw"]
    assert probe("1 0 1 0")["confirmed"] == {key}
    assert not probe("1 0 0 0", {key})["confirmed"]
    assert not probe("0 0 1 0")["confirmed"] and not probe("1 0 0 0")["confirmed"]
    mixed, _, _ = comparisons([("d", "p", [])], [(0, (0, 5), 0), (0, (5, 10), 1)],
                              {0: {}}, ["Bail"], ["1 0 0 0", "0 0 0 1"], set(), set())
    assert not mixed["confirmed"]
    for answer in ("1 1 0 0", "1 0 1 0", "-"):
        assert probe(answer, {key})["withdraw"] == {key}
    for other_read in ("-", "0 0 0 0", "1 1 0 0"):
        arms, _, _ = comparisons([("d", "p", [])], [(0, (0, 9), 0), (0, (0, 9), 1)],
                                  {0: {"Bail": {(0, 9)}}}, ["Bail"], ["1 0 0 0", other_read], {key}, {key})
        assert arms["withdraw"] == {key}
    for additional in (None, (5, 9)):
        assert probe("1 0 0 0", {key}, {(0, 5), additional})["withdraw"] == {key}


def check_assets():
    from owner_assets import TYPE, match, arms, eligible_question, variants, same_clause
    q = dict(same=True, explicitForm=True, scores={'Search': .51}, labels=['Search'])
    readings = [('甲', {'Search': .51, TYPE: .02}), ('乙', {'Search': .51, TYPE: .03})]
    assert match(readings, {'甲': True, '乙': False}, '甲乙', q) == ('甲', .02)
    for forms in ({'甲': True, '乙': True}, {}, {'乙': False}):
        try:
            match(readings, forms, '甲乙', q)
        except ValueError:
            pass
        else:
            raise AssertionError('Ambiguous or absent cache match')
    for whole, limited, anchor, many, expected in [
            (False, False, False, True, True), (True, False, True, False, True),
            (True, False, True, True, False), (True, True, True, False, False),
            (True, False, False, False, False)]:
        assert eligible_question(dict(whole=whole, limited=limited),
                                 dict(anchor=anchor, many=many)) == expected
    assert list(variants('甲', '甲查扣乙')) == ['甲扣押乙', '甲乙']
    assert list(variants('查扣', '查扣甲')) == ['查扣甲', '查扣甲']
    assert list(variants('甲甲', '甲查扣甲甲')) == ['甲扣押甲甲', None]
    assert list(variants('扣扣', '扣查封扣扣')) == [None, None]
    key = 'd', 'p', TYPE
    def compare(body, entries, base, tables=(), bits='010'):
        return arms({'d': body}, base, ({key: entries}, set(tables)), list(bits))
    assert same_clause('甲', '查扣甲財物')
    assert not same_clause('甲', '甲，查扣財物') and not same_clause('查扣', '查扣財物')
    weak = ((0, 3), .01, True, True, (0, 1, 2), True)
    assert compare('甲現金', [weak], set())['clause_low'] == {key}
    assert compare('甲現金', [weak], set())['explicit'] == {key}
    assert not compare('甲現金', [weak], set(), bits='01-')['rewrite']
    strong = ((0, 3), .4, True, True, (), False)
    blocked = ((0, 3), .8, False, False, (), False)
    assert not compare('甲手機', [strong], {key})['combined']
    assert not compare('甲現金', [blocked], {key})['eligible']
    assert compare('甲現金', [blocked, strong], {key})['combined'] == {key}
    assert compare('甲手機', [strong], {key}, [key])['combined'] == {key}
    assert compare('甲手機', [weak], {key})['combined'] == {key}
    assert compare('甲現金', [weak], {('d', 'p', TYPE + '-Negated')})['low'] == {('d', 'p', TYPE + '-Negated')}

    from owner_assets import context_additions
    def pair(bits, eligible=True, original='0', guarded=frozenset()):
        return context_additions({key: [((0, 3), (4, 7), eligible, 0, (0, 1, 2))]}, [original], list(bits), guarded)
    assert pair('011', guarded={('d', 'p', TYPE + '-Negated')}) == ({}, {})
    assert pair('011') == ({key: {(0, 3)}}, {key: {(0, 3)}})
    assert pair('010') == ({key: {(0, 3)}}, {})
    for case in (pair('111'), pair('01-'), pair('011', False), pair('011', original='1')):
        assert case == ({}, {})


def check_scope():
    from owner_scope import alignment, challenges, propose, shared
    docs = {'d': '甲乙均遭逮捕。甲乙訊問。'}
    act, other = (0, 7), (7, 12)
    key = ('d', 1, 'Arrest')
    named = {('d', act): {1, 2}, ('d', other): {1, 2}}
    actors = {('d', act, 'Arrest'): {2}, ('d', other, 'Questioning'): {1, 2}}
    proposed = propose(docs, set(), actors, named)
    for tag in ('peer', 'linked', 'joint', 'group', 'joint_word', 'joint_group'):
        assert proposed[tag].get(key) == {(act, 2)}
    blocked = {('d', 1, 'Arrest-Negated')}
    assert not propose(docs, blocked, actors, named)['peer']
    assert not propose(docs, set(), actors, {**named, ('d', act): {1}})['peer']
    for label in ('prior', 'Arrest-Negated'):
        altered = {('d', act, 'Arrest'): {2}, ('d', other, label): {1, 2}}
        assert not propose(docs, set(), altered, named)['linked']
    assert not shared([((6, 10), 'Questioning')], act, 'Arrest')
    assert shared([(other, 'Questioning')], act, 'Arrest')
    assert not challenges(docs, {key: {other}}, {key})[1]
    assert not challenges(docs, {key: {act, other}}, set())[1]
    assert challenges(docs, {key: {other}}, set())[1] == {key}
    appeal = ('d', 1, 'Appeal-Negated')
    for text, rejected in [('駁回上訴', False), ('上訴，另案駁回', True)]:
        assert bool(challenges({'d': text}, {appeal: {(0, len(text))}}, set())[2]) == rejected
    hits = {(act, 2)}
    peer = ('d', 2, 'Arrest')
    own = {key: {(4, 6, False)}}
    assert alignment(key, hits, own) == (True, False)
    assert alignment(key, hits, {**own, peer: {(4, 6, True)}}) == (True, False)
    assert alignment(key, hits, {**own, peer: {(4, 6, False)}}) == (True, True)
    assert alignment(key, {(other, 2)}, own) == (False, False)


check_scope()
check_assets()
check_occurrences()
check_spellings()
check_owner_limits()
check_prior_controls()
check_local_contrast()
check_frontier()
check_owner_context()
check_owner_hybrid()

check_owner_probe()
check_profile_gate()
check_undetermined_reference()
print("selfcheck OK")
