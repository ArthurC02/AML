import hashlib
import json
import pathlib
import subprocess
import sys
import tempfile


def _run(dll, args, expected=0):
    result = subprocess.run(["dotnet", dll, *map(str, args)], capture_output=True, timeout=180)
    assert result.returncode == expected, (args[0], result.returncode)


def _check_identity(dll, root):
    identity = root / "identity.jsonl"
    payload = {
        "doc": "fold",
        "text": "\uf9e1\uff21女士出席。李B先生到庭。",
        "people": [{"id": "1", "mentions": ["李A"]}, {"id": "2", "mentions": ["\uf9e1\uff22"]}],
    }
    identity.write_text(json.dumps(payload), encoding="utf-8")
    counts = root / "identity.tsv"
    _run(dll, ("identity-evidence", f"news={identity}", f"out={counts}"))
    assert "news\tall\tgender\t2\t2\t1.000000" in counts.read_text().splitlines()


def _write_manifest(root):
    rows = []
    for doc, text in [
        ("a", "被告王大明及被告林美玲涉嫌詐欺，檢察官對王大明及林美玲提起公訴。甲公司發表聲明。"),
        ("b", "今天天氣晴朗。"),
    ]:
        file = root / (doc + ".main.txt")
        file.write_bytes(text.encode("utf-8-sig"))
        rows.append({"id": doc, "path": str(file), "sha256": hashlib.sha256(file.read_bytes()).hexdigest()})
    manifest = root / "manifest.jsonl"
    manifest.write_bytes("".join(json.dumps(r) + "\n" for r in rows).encode())
    return manifest, hashlib.sha256(manifest.read_bytes()).hexdigest(), rows


def _check_fresh_readers(dll, root, dataset, classifier):  # noqa: PLR0913
    answers = root / "answers.jsonl"
    answers.write_text(json.dumps({"doc": "a", "persons": [{"id": "1", "stage": "INDICTED"}]}), encoding="utf-8")
    output = root / "readers.tsv"
    _run(dll, ("fresh-readers", dataset, answers, classifier, output))
    header, first, second = [line.split("\t") for line in output.read_text().splitlines()]
    assert header == ["doc", "id", "rules", "classifier", "llm"]
    assert first[:2] == ["a", "1"] and first[-1] == "Indicted" and second[:2] == ["a", "2"] and second[-1] == "MISSING"
    assert all(row[2] == "Indicted" and row[3] != "MISSING" for row in (first, second))


def _check_fresh_set(dll, root, news, classifier):  # noqa: PLR0913
    manifest, digest, rows = _write_manifest(root)
    directory = root / "output"
    bad_file = pathlib.Path(rows[1]["path"])
    original = bad_file.read_bytes()
    bad_file.write_bytes(b"mismatch")
    _run(dll, ("fresh-set", manifest, digest, news, directory), expected=1)
    assert not directory.exists()
    bad_file.write_bytes(original)
    _run(dll, ("fresh-set", manifest, digest, news, directory))
    dataset = directory / "fresh1.jsonl"
    (doc,) = map(json.loads, dataset.read_text(encoding="utf-8").splitlines())
    assert set(doc) == {"doc", "text", "persons"} and doc["doc"] == "a"
    assert doc["text"] == pathlib.Path(rows[0]["path"]).read_text(encoding="utf-8-sig")
    assert [p["id"] for p in doc["persons"]] == ["1", "2"]
    assert {p["forms"][0] for p in doc["persons"]} == {"王大明", "林美玲"}
    assert all(set(p) == {"id", "forms"} for p in doc["persons"])
    assert (directory / "no_person.txt").read_text().splitlines() == ["b"]
    _check_fresh_readers(dll, root, dataset, classifier)


def main(dll, news, classifier):
    with tempfile.TemporaryDirectory() as temp:
        root = pathlib.Path(temp)
        _check_identity(dll, root)
        _check_fresh_set(dll, root, news, classifier)
    print("fresh readers selfcheck OK")


if __name__ == "__main__":
    main(*sys.argv[1:])
