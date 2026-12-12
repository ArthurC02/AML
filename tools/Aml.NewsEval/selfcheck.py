"""Check the news evaluator on invented documents. Pass its built DLL and the NER20/event43 model pair."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile
import unittest


def json_lines(path, records):
    path.write_text("".join(json.dumps(row) + "\n" for row in records), encoding="utf-8")


class ReadingFoldTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.cache = self.root / "cache"
        self.cache.mkdir()
        labels = self.root / "labels/v10/ver"
        labels.mkdir(parents=True)
        self.memo = self.cache / "evcache-train.tsv"
        docs, tags = [], []
        for doc, role, letter in [("one", "Suspect", "\uff21"), ("two", "Victim", "A")]:
            name = "\uf9e1\u5c0f\u77f3"
            sentence = f"{name}今年\uff14\uff15歲，案{letter}已起訴。"
            event = {"mention": name, "sentence": sentence, "labels": ["Indictment"]}
            party = {"id": "P1", "party": role, "mentions": [name], "role": "PER-" + role,
                     "descriptors": [{"kind": "AGE", "text": "\uff14\uff15歲"}]}
            docs.append({"doc": doc, "text": "  " + sentence, "ids": [], "people": [party], "events": [event]})
            tags.append({"doc": doc, "roles": ["PER-" + role], "spans": [[2, len(name), 0]]})
            reference = {"persons": [party], "orgs": [], "events": [
                {"persons": ["P1"], "orgs": [], "type": "Indictment", "certainty": "Stated"}]}
            (labels / (doc + ".json")).write_text(json.dumps(reference), encoding="utf-8")
        json_lines(self.root / "train.jsonl", docs)
        json_lines(self.cache / "tags-train.jsonl", tags)
        first = docs[0]["events"][0]
        self.memo.write_text(f'{name}\t{first["sentence"]}\t{{"Indictment":0.91}}\n', encoding="utf-8")
        self.quote_length = len(first["sentence"])

    def evaluate(self, *args):
        result = subprocess.run(["dotnet", dll, models, "train", f"out={self.root}", f"cache={self.cache}", *args],
                                capture_output=True, encoding="utf-8", errors="replace")
        self.assertEqual(result.returncode, 0, result.stderr)
        return result.stdout

    def test_identifiers(self):
        output = self.evaluate("idents")
        self.assertIn("AGE: tp 2 fp 0 fn 0", output)

    def test_cached_events_and_offsets(self):
        memo = self.memo.read_bytes()
        self.evaluate("cached", "e2e", "min=0.4", "identities=identities.jsonl")
        entities = [json.loads(row) for row in (self.root / "identities.jsonl").read_text().splitlines()]
        self.assertEqual([(e["doc"], e["role"], e["scoreId"]) for e in entities],
                         [("one", "Suspect", "P1"), ("two", "Victim", "P1")])
        self.assertEqual(entities[0]["events"], [
            {"step": "Indictment", "start": 2, "size": self.quote_length, "prob": 0.91}])
        self.assertEqual(self.memo.read_bytes(), memo)

    def test_page_role(self):
        # Give even a raw-text cache lookup a hit, so this checks the page/gold role join on its own.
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
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll", type=Path)
    parser.add_argument("models", type=Path)
    args = parser.parse_args()
    dll, models = args.dll.resolve(), args.models.resolve()
    unittest.main(argv=[__file__])
