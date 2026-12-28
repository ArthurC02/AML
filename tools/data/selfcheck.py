import json
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile

HERE = pathlib.Path(__file__).resolve().parent
T = pathlib.Path(tempfile.mkdtemp(prefix="aml-bundle-selfcheck-"))
os.environ["AML_DATA"] = str(T / "src-data")
os.environ["AML_TRAIN"] = str(T / "src-train")
os.environ["AML_EVAL"] = str(T / "src-eval")
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
import bundle
import pseudonymise

FULL, OTHER = "王大明", "李小華"
T1 = "被告王大明涉嫌詐欺，王○○到案。大明表示不知情。\n證人李小華作證。本案由地方檢察署偵辦，並已移送法院審理，相關人員均已到庭說明。"
T2 = "被告李小華經起訴。本案另有其他關係人。"
FSC = pathlib.Path("aml-data/product-fsc/round-01")


def w(p, s):
    p = pathlib.Path(p)
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(s, encoding="utf-8")


def jl(rows):
    return "".join(json.dumps(r, ensure_ascii=False) + "\n" for r in rows)


def py(*a):
    return subprocess.run(
        [sys.executable, "-I", "-X", "utf8", "-B", *map(str, a)],
        capture_output=True,
        text=True,
        encoding="utf-8",
    )


def _expect_surname_error(root, parts):
    try:
        pseudonymise.common_surnames(root)
    except SystemExit as error:
        assert error.code and all(str(part) in str(error) for part in parts), error
    else:
        raise AssertionError(parts)


def check_surnames():
    root = T / "lookup"
    folder = root / "src/Aml.Core/PublicTextReading"
    old, new = folder / "Stages/Wording/Words.cs", folder / "NamedPersons/Surnames.cs"
    declaration = 'internal const string CommonSurnames =\n    "王李";\n'
    retired = "// " + declaration + "/*\n" + declaration + "*/\n"
    w(old, retired)
    _expect_surname_error(root, ("missing", folder))
    w(old, declaration)
    assert pseudonymise.common_surnames(root) == "王李"
    w(new, declaration)
    _expect_surname_error(root, ("ambiguous", old, new))
    w(old, retired)
    assert pseudonymise.common_surnames(root) == "王李"
    w(new, declaration * 2)
    _expect_surname_error(root, ("ambiguous", new))


def _seed_labels_and_raw(data_dir):
    event = {
        "sentence": "被告王大明涉嫌詐欺，王○○到案。",
        "trigger": "明涉嫌",
        "persons": ["P1"],
        "orgs": [],
        "also": ["大明表示不知情。"],
    }
    p1 = {"id": "P1", "party": "Suspect", "mentions": [FULL, "大明", "王○○"], "descriptors": []}
    p2 = {"id": "P2", "party": "Witness", "mentions": [OTHER], "descriptors": []}
    w(
        data_dir / "labels/v6/ver/jd-0001.json",
        json.dumps({"doc": "jd-0001", "persons": [p1, p2], "orgs": [], "events": [event]}, ensure_ascii=True),
    )
    w(
        data_dir / "labels/v6/ver/jd-0002.json",
        json.dumps(
            {
                "doc": "jd-0002",
                "persons": [{"id": "P1", "party": "Suspect", "mentions": [OTHER]}],
                "orgs": [],
                "events": [],
            },
            ensure_ascii=False,
        ),
    )
    w(data_dir / "judgments/jd-0001.main.txt", T1)
    w(data_dir / "judgments/jd-0002.main.txt", T2)
    w(data_dir / "judgments/jd-0001.html", "<html>not in the closure</html>")
    w(
        data_dir / "court/raw/index.jsonl",
        jl([{"id": "jd-0001", "url": "u1", "title": "t1"}, {"id": "jd-0002", "url": "u2", "title": "t2"}]),
    )
    w(data_dir / "labels/tools/guideline.md", "quotes " + OTHER)
    w(data_dir / "labels/tools/check.py", "#")
    w(data_dir / "labels/tools/crawl-src/Program.cs", "//")
    w(
        data_dir / "product-fsc/round-01/documents.jsonl",
        jl([{"doc": "fsc-invented", "text": "Test Person Example Fund"}]),
    )
    w(data_dir / "product-fsc/round-01/attribution.jsonl", jl([{"doc": "fsc-invented", "title": "Invented release"}]))


def _seed_train_and_eval(train_dir, eval_dir):
    s, s2 = T1.index(FULL), T1.index(OTHER)
    w(
        train_dir / "data-r12/ner-train.jsonl",
        jl(
            [
                {"doc": "jd-0001", "text": T1, "spans": [[s, s + 3, "PER-Suspect"], [s2, s2 + 3, "PER-Other"]]},
                {"doc": "jd-0002", "text": T2, "spans": []},
            ]
        ),
    )
    w(train_dir / "data-r12/split.json", json.dumps({"train": ["jd-0001", "jd-0002"], "dev": [], "test": []}))
    w(
        train_dir / "measurements/report/dev-stage.jsonl",
        jl(
            [
                {
                    "doc": "jd-0002",
                    "text": T2,
                    "people": [{"id": "P1", "role": "PER-Suspect", "party": "Suspect", "mentions": [OTHER]}],
                    "events": [],
                }
            ]
        ),
    )
    w(
        train_dir / "gemma-ft/data/train.jsonl",
        jl([{"messages": [{"role": "user", "content": "x " + T1}, {"role": "assistant", "content": "{}"}]}]),
    )
    w(train_dir / "models/bert-base-chinese/model.safetensors", "weights, never bundled")
    w(train_dir / "downloads/aml47/onnx/model.onnx", "classifier")
    w(train_dir / "downloads/aml47/onnx/vocab.txt", OTHER)
    w(train_dir / "measurements/aml43-pair/ner/model.onnx", "ner")
    w(train_dir / "measurements/aml43-pair/ev/sub/x.onnx", "ev")
    w(train_dir / "measurements/aml43-pair/cache/tags-dev.jsonl", jl([{"doc": "jd-0001"}]))
    w(
        eval_dir / "dev.jsonl",
        jl(
            [
                {"doc": "jd-0001", "text": T1, "people": [{"id": "P1", "role": "PER-Suspect", "mentions": [FULL]}]},
                {"doc": "jd-0002", "text": T2, "people": []},
            ]
        ),
    )
    w(eval_dir / "sg-dev-r17.tsv", "jd-0001\tP1\tindicted\tunknown\njd-0002\tP1\tindicted\tunknown\n")
    w(eval_dir / "sg-dev2-r17.tsv", "x\tjd-0001#P1\n")
    w(eval_dir / "evids-dev.jsonl", jl([{"key": "jd-0001:P1"}]))
    w(eval_dir / "e2e-dev1-x.tsv", "a result dump, not bundled")


def _check_build_and_verify(orig):
    bundle.build(orig)
    with open(orig / "MANIFEST.json", encoding="utf-8") as f:
        m = json.load(f)
    got = {item["path"] for item in m["files"]}
    assert "aml-data/judgments/jd-0001.html" not in got and not any("safetensors" in p for p in got)
    want = {
        "aml-train/downloads/aml47/onnx/model.onnx",
        "aml-train/measurements/aml43-pair/ner/model.onnx",
        "aml-data/labels/tools/guideline.md",
        "aml-data/labels/tools/check.py",
        "aml-eval/dev.jsonl",
        "aml-eval/sg-dev-r17.tsv",
        "aml-train/measurements/aml43-pair/ev/sub/x.onnx",
    }
    assert want <= got
    assert not any("cache/" in p or "crawl-src" in p or "e2e-dev1" in p for p in got)
    assert {x["role"] for x in m["files"] if x["path"].startswith("aml-train/downloads/aml47/")} == {"model"}
    assert {x["role"] for x in m["files"]} >= {"labels", "raw", "train", "dev", "split"}
    assert m["sets"]["dev report:dev-stage"]["suspects"] == 1
    assert bundle.verify(orig)
    _check_tamper(orig, "aml-data/judgments/jd-0002.main.txt", lambda b: b + b"x")
    _check_tamper(orig, "aml-train/measurements/aml43-pair/ner/model.onnx", lambda b: b"x" + b[1:])


def _check_tamper(orig, rel, mutate):
    target = orig / rel
    keep = target.read_bytes()
    target.write_bytes(mutate(keep))
    assert not bundle.verify(orig)
    target.write_bytes(keep)
    assert bundle.verify(orig)


def _check_pseudo(orig, pseudo):
    r = py(HERE / "pseudonymise.py", orig, pseudo, "--map", orig / "PSEUDONYM-MAP.json", "--seed", "00" * 32)
    assert r.returncode == 0, r.stderr[-800:]
    assert FULL not in r.stdout + r.stderr and OTHER not in r.stdout + r.stderr
    assert "inventory forms left unreplaced 0" in r.stdout, r.stdout
    assert (orig / "PSEUDONYM-MAP.json").exists() and not list(pseudo.rglob("PSEUDONYM-MAP.json"))
    with open(orig / "PSEUDONYM-MAP.json", encoding="utf-8") as f:
        mp = json.load(f)["map"]
    ps = mp[FULL]
    s, s2 = T1.index(FULL), T1.index(OTHER)
    assert len(ps) == 3 and ps != FULL and mp["大明"] == ps[1:] and mp["王○○"] == ps[0] + "○○"
    row = json.loads((pseudo / "aml-train/data-r12/ner-train.jsonl").read_text(encoding="utf-8").splitlines()[0])
    assert row["text"][s : s + 3] == ps and row["text"][s2 : s2 + 3] == mp[OTHER]
    lab = json.loads((pseudo / "aml-data/labels/v6/ver/jd-0001.json").read_text(encoding="utf-8"))
    assert lab["persons"][0]["mentions"] == [ps, ps[1:], ps[0] + "○○"]
    ev, raw1 = lab["events"][0], (pseudo / "aml-data/judgments/jd-0001.main.txt").read_text(encoding="utf-8")
    assert (
        ev["sentence"] in raw1
        and ev["trigger"] in ev["sentence"]
        and ev["also"][0] in raw1
        and FULL not in ev["sentence"]
    )
    _check_pseudo_files(orig, pseudo)


def _check_pseudo_files(orig, pseudo):
    non_models = [q for q in pseudo.rglob("*") if q.is_file() and not bundle.is_model(q.relative_to(pseudo).as_posix())]
    assert all(all(tok not in q.read_text(encoding="utf-8") for tok in (FULL, "大明", OTHER)) for q in non_models)
    assert (pseudo / "aml-train/downloads/aml47/onnx/vocab.txt").read_bytes() == (
        orig / "aml-train/downloads/aml47/onnx/vocab.txt"
    ).read_bytes()
    assert not (pseudo / "aml-data/labels/tools").exists()
    assert bundle.verify(pseudo)
    assert py(HERE / "pseudonymise.py", orig, orig / "inside", "--map", orig / "PSEUDONYM-MAP.json").returncode != 0
    assert py(HERE / "pseudonymise.py", orig, T / "x", "--map", T / "map.json").returncode != 0
    assert not (T / "map.json").exists()


def _check_remove(orig, pseudo):
    sp = orig / "aml-train/data-r12/split.json"
    sp.write_bytes(b"\xef\xbb\xbf" + sp.read_bytes().replace(b"\n", b"\r\n") + b"\r\n")
    crlf_manifest = b"\r\n" in (orig / "MANIFEST.json").read_bytes()
    rc = bundle.remove("jd-0001", orig)
    assert rc["files still naming the id (not edited)"] == 2
    assert not (orig / "aml-data/judgments/jd-0001.main.txt").exists()
    assert not (orig / "aml-data/labels/v6/ver/jd-0001.json").exists()
    assert "jd-0001" not in (orig / "aml-train/data-r12/ner-train.jsonl").read_text(encoding="utf-8")
    assert "jd-0001" not in (orig / "aml-data/court/raw/index.jsonl").read_text(encoding="utf-8")
    assert all(
        "jd-0001" not in (orig / "aml-eval" / n).read_text(encoding="utf-8") for n in ("dev.jsonl", "sg-dev-r17.tsv")
    )
    with open(sp, encoding="utf-8-sig") as f:
        assert json.load(f)["train"] == ["jd-0002"]
    b = sp.read_bytes()
    assert b.startswith(b"\xef\xbb\xbf") and b.endswith(b"\r\n") and b.count(b"\n") == b.count(b"\r\n")
    assert (b"\r\n" in (orig / "MANIFEST.json").read_bytes()) == crlf_manifest
    assert (orig / "aml-train/gemma-ft/data/train.jsonl").read_text(encoding="utf-8") == ""
    _check_remove_tail(orig, pseudo)


def _check_remove_tail(orig, pseudo):
    with open(orig / "PSEUDONYM-MAP.json", encoding="utf-8") as f:
        mp2 = json.load(f)["map"]
    assert FULL not in mp2 and "大明" not in mp2 and OTHER in mp2
    assert bundle.verify(orig)
    bundle.remove("jd-0001", pseudo)
    assert bundle.verify(pseudo) and not (pseudo / "aml-data/judgments/jd-0001.main.txt").exists()
    (pseudo / "extra").mkdir()
    assert not bundle.verify(pseudo)
    (pseudo / "extra").rmdir()
    assert (orig / FSC / "documents.jsonl").is_file() and not (pseudo / FSC).exists()
    assert bundle.remove("fsc-invented", orig)["jsonl lines dropped"] == 2
    assert all(not (orig / FSC / file).read_text(encoding="utf-8") for file in ("documents.jsonl", "attribution.jsonl"))
    assert bundle.verify(orig)


def main():
    check_surnames()
    _seed_labels_and_raw(T / "src-data")
    _seed_train_and_eval(T / "src-train", T / "src-eval")
    orig, pseudo = T / "bundle/original", T / "bundle/pseudonymised"
    _check_build_and_verify(orig)
    _check_pseudo(orig, pseudo)
    _check_remove(orig, pseudo)
    shutil.rmtree(T, ignore_errors=True)
    print("selfcheck OK")


if __name__ == "__main__":
    main()
