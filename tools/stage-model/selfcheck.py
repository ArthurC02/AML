import os
import sys

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [here, os.path.dirname(here)]
import gold

import label_text

assert label_text.normalise("ＡＢ１２！？；") == "AB12!?;"
assert label_text.normalise("㍿") == "㍿" and len(label_text.normalise("張文華㍿")) == 4
assert list(label_text.occurrences("張文華與張文華", "張文華")) == [(0, 3), (4, 7)]
assert list(label_text.occurrences("aaa", "aa")) == [(0, 2), (1, 3)]
assert list(label_text.occurrences("abc", "")) == [] and list(label_text.occurrences("abc", "x")) == []
assert label_text.event_label({"type": "Conviction", "certainty": "Stated"}) == "Conviction"
assert label_text.event_label({"type": "Conviction", "certainty": "Negated"}) == "Conviction-Negated"

assert gold.source("dev2") == gold.REPORT + "dev2-stage.jsonl"
assert gold.source("accept4") == gold.COURT + "accept4.jsonl"
assert gold.stage([]) == "UNKNOWN" and gold.stage(["prior"]) == "UNKNOWN"
assert gold.stage(["Indictment-Requested"]) == "UNKNOWN"
assert gold.stage(["Search"]) == "ALLEGED"
assert gold.stage(["WantedNotice", "Search"]) == "WANTED"
assert gold.stage(["Indictment", "Conviction-Negated"]) == "INDICTED"
assert gold.stage(["Indictment", "NonIndictment"]) == "DISMISSED"
assert gold.stage(["Acquittal", "Indictment"]) == "ACQUITTED"
assert gold.stage(["Acquittal", "Conviction"]) == "CONVICTED"

doc = {
    "people": [
        {"id": "P1", "role": "PER-Suspect", "party": "Suspect", "mentions": ["張文華", "張某"]},
        {"id": "P2", "role": "PER-Suspect", "party": "Suspect", "mentions": ["李小四"]},
        {"id": "P3", "role": "PER-Other", "party": "Witness", "mentions": ["王大同"]},
        {"id": "O1", "role": "ORG-Suspect", "party": "Suspect", "mentions": ["某公司"]},
    ],
    "events": [
        {"mention": "張某", "labels": ["Indictment"]},
        {"mention": "張文華", "labels": ["Conviction", "prior"]},
        {"mention": "李小四", "labels": ["Conviction-Negated", "Search"]},
        {"mention": "王大同", "labels": ["Conviction"]},
        {"mention": "某公司", "labels": ["Conviction"]},
    ],
}
assert [p["id"] for p in gold.suspects(doc)] == ["P1", "P2"]
assert {p["id"]: gold.person_stage(doc, p) for p in gold.suspects(doc)} == {"P1": "INDICTED", "P2": "ALLEGED"}
assert gold.person_stage({"people": [], "events": []}, {"mentions": ["張文華"]}) == "UNKNOWN"

print("selfcheck OK")
