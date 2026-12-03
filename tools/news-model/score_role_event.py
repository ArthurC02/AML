"""Score exact (document, party, gold-schema role, typed event) sets from a product .pv dump."""
import argparse
import json
from pathlib import Path

import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))


def counts(gold, predicted):
    tp = len(gold & predicted)
    fp = len(predicted - gold)
    fn = len(gold - predicted)
    denominator = 2 * tp + fp + fn
    return dict(tp=tp, fp=fp, fn=fn, f1=2 * tp / denominator if denominator else None)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('split', choices=['dev', 'dev2'])
    parser.add_argument('dump', type=Path)
    args = parser.parse_args()
    import paths
    from prep import event_label
    if args.split == 'dev':
        folder = Path(paths.round_dir(paths.ROUND))
        sources = ['v6/ver', 'v6/npa/fin', 'v7/ver', 'review-current/fix']
    else:
        folder = Path(paths.DEV2)
        sources = ['v10/ver']
    documents = set(json.loads((folder / 'split.json').read_bytes())['dev'])
    gold = set()
    for doc in documents:
        candidates = [Path(paths.LABELS) / source / (doc + '.json') for source in sources]
        source = next((p for p in reversed(candidates) if p.exists()), None)
        if source is None:
            raise FileNotFoundError('Missing event reference')
        ref = json.loads(source.read_bytes())
        roles = {p['id']: p['party'] for p in ref.get('persons', []) + ref.get('orgs', [])}
        for event in ref['events']:
            for party in event['persons'] + event['orgs']:
                gold.add((doc, party, roles[party], event_label(event)))
                if event.get('prior'):
                    gold.add((doc, party, roles[party], 'prior'))
    predicted = set()
    for line in args.dump.read_text(encoding='utf-8-sig').splitlines():
        fields = line.split('\t')
        if len(fields) != 14 or fields[0] not in documents:
            raise ValueError('Expected a product .pv row from the requested dev split')
        doc, party, event, probability = fields[:4]
        score = float(probability)
        if not 0 <= score <= 1:
            raise ValueError('Invalid event probability')
        if score >= 0.40:
            predicted.add((doc, party, fields[-2], event))
    print(json.dumps(dict(documents=len(documents), **counts(gold, predicted))))


if __name__ == '__main__':
    try:
        main()
    except (OSError, KeyError, ValueError, TypeError) as error:
        raise SystemExit(f'Cannot score role events ({type(error).__name__})') from None
