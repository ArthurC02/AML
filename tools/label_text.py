import unicodedata


def normalise(s):
    return "".join(n if len(n := unicodedata.normalize("NFKC", c)) == 1 else c for c in s)


def occurrences(text, s):
    i = text.find(s)
    while i >= 0 and s:
        yield i, i + len(s)
        i = text.find(s, i + 1)


def event_label(e):
    return e["type"] if e["certainty"] == "Stated" else f"{e['type']}-{e['certainty']}"
