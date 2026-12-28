import argparse
import json
import subprocess
import tempfile
import unittest
from pathlib import Path


def json_lines(path, records):
    path.write_text("".join(json.dumps(row) + "\n" for row in records), encoding="utf-8")


def _seed_pair(root, cache):
    labels = root / "labels/v10/ver"
    labels.mkdir(parents=True)
    docs, tags = [], []
    name = "\uf9e1\u5c0f\u77f3"
    for doc, role, letter in [("one", "Suspect", "\uff21"), ("two", "Victim", "A")]:
        sentence = f"{name}今年\uff14\uff15歲，案{letter}已起訴。"
        party = {
            "id": "P1",
            "party": role,
            "mentions": [name],
            "role": "PER-" + role,
            "descriptors": [{"kind": "AGE", "text": "\uff14\uff15歲"}],
        }
        docs.append(
            {
                "doc": doc,
                "text": "  " + sentence,
                "ids": [],
                "people": [party],
                "events": [{"mention": name, "sentence": sentence, "labels": ["Indictment"]}],
            }
        )
        tags.append({"doc": doc, "roles": ["PER-" + role], "spans": [[2, len(name), 0]]})
        ref = {
            "persons": [party],
            "orgs": [],
            "events": [{"persons": ["P1"], "orgs": [], "type": "Indictment", "certainty": "Stated"}],
        }
        (labels / (doc + ".json")).write_text(json.dumps(ref), encoding="utf-8")
    json_lines(root / "train.jsonl", docs)
    json_lines(cache / "tags-train.jsonl", tags)
    first = docs[0]["events"][0]
    memo = cache / "evcache-train.tsv"
    memo.write_text(f'{name}\t{first["sentence"]}\t{{"Indictment":0.91}}\n', encoding="utf-8")
    return memo, len(first["sentence"])


class ReadingFoldTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.cache = self.root / "cache"
        self.cache.mkdir()
        self.memo, self.quote_length = _seed_pair(self.root, self.cache)

    def evaluate(self, *args):
        result = subprocess.run(
            ["dotnet", dll, models, "train", f"out={self.root}", f"cache={self.cache}", *args],
            capture_output=True,
            encoding="utf-8",
            errors="replace",
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        return result.stdout

    def test_identifiers(self):
        self.assertIn("AGE: tp 2 fp 0 fn 0", self.evaluate("idents"))

    def test_cached_events_and_offsets(self):
        memo = self.memo.read_bytes()
        self.evaluate("cached", "e2e", "min=0.4", "identities=identities.jsonl")
        entities = [json.loads(row) for row in (self.root / "identities.jsonl").read_text().splitlines()]
        self.assertEqual(
            [(e["doc"], e["role"], e["scoreId"]) for e in entities], [("one", "Suspect", "P1"), ("two", "Victim", "P1")]
        )
        self.assertEqual(
            entities[0]["events"], [{"step": "Indictment", "start": 2, "size": self.quote_length, "prob": 0.91}]
        )
        self.assertEqual(self.memo.read_bytes(), memo)

    def test_page_role(self):
        docs_file = self.root / "train.jsonl"
        victim = json.loads(docs_file.read_text().splitlines()[1])
        victim["text"] = victim["text"].translate(str.maketrans("\uf9e1\uff14\uff15", "\u674e45"))
        json_lines(docs_file, [victim])
        output = self.evaluate("cached", "kyc=dev2", "min=0.4", f"labels={self.root / 'labels'}")
        self.assertIn("PAGE ROLE dev2 Victim TP=1 FP=0 FN=0", output)

    def test_kyc_undetermined_event_does_not_score_either_way(self):
        docs_file = self.root / "train.jsonl"
        json_lines(docs_file, [json.loads(docs_file.read_text().splitlines()[0])])
        label_path = self.root / "labels/v10/ver/one.json"
        label = json.loads(label_path.read_bytes())
        event = label["events"][0]
        event["undetermined"] = True
        label["events"].append({**event, "type": "Search"})
        label_path.write_text(json.dumps(label), encoding="utf-8")
        args = ("cached", "kyc=dev2", "min=0.4", f"labels={self.root / 'labels'}")
        self.assertIn("KYC dev2 all TP=1 FP=0 FN=0", self.evaluate(*args))
        label["events"].append({**event, "undetermined": False})
        label_path.write_text(json.dumps(label), encoding="utf-8")
        self.assertIn("KYC dev2 all TP=2 FP=0 FN=0", self.evaluate(*args))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Check the news evaluator on invented documents.")
    parser.add_argument("dll", type=Path)
    parser.add_argument("models", type=Path)
    args = parser.parse_args()
    dll, models = args.dll.resolve(), args.models.resolve()
    unittest.main(argv=[__file__])
