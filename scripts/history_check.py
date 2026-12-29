"""Prove that an update, a roll back or an uninstall kept the history.

  history_check.py save  <pulse.db> <list.json>   writes down every recorded reading
  history_check.py check <pulse.db> <list.json>   fails if one of them is gone or changed
"""
import json
import sqlite3
import sys

# Readings and token records are only ever added. Minute totals keep growing, so they are not compared.
TABLES = {'metrics': 'time,id,value', 'usage': 'id,source,model,time,input,output'}


def rows(database):
    db = sqlite3.connect(f'file:{database}?mode=ro', uri=True)
    try:
        return {name: [list(r) for r in db.execute(f'select {columns} from {name}')] for name, columns in TABLES.items()}
    finally:
        db.close()


action, database, listing = sys.argv[1:]
now = rows(database)
if action == 'save':
    assert now['metrics'], 'No readings were recorded, so there is nothing to compare'
    with open(listing, 'w', encoding='utf-8') as f:
        json.dump(now, f)
    print('Saved', {name: len(r) for name, r in now.items()})
else:
    assert action == 'check', 'Use save or check'
    with open(listing, encoding='utf-8') as f:
        before = json.load(f)
    for name, expected in before.items():
        missing = {tuple(r) for r in expected} - {tuple(r) for r in now[name]}
        assert not missing, f'{len(missing)} of {len(expected)} rows of {name} are gone or changed'
    print('Kept', {name: len(r) for name, r in before.items()}, 'and now holds', {name: len(r) for name, r in now.items()})
