#!/usr/bin/env python3
"""Report what a freshly exported spec changes against the SDK's openapi.json.

Usage: diff-spec.py <sdk-root> <new-spec.json>. Lists added, removed and changed operations,
then checks every streaming endpoint against the hand-written *.Streaming.cs wrappers.
"""

import json
import re
import sys
from pathlib import Path

if len(sys.argv) != 3:
    sys.exit("usage: diff-spec.py <sdk-root> <new-spec.json>")
root, new_path = Path(sys.argv[1]), Path(sys.argv[2])
try:
    old = json.loads((root / "openapi.json").read_text(encoding="utf-8"))
    new = json.loads(new_path.read_text(encoding="utf-8"))
except (OSError, json.JSONDecodeError) as error:
    sys.exit(f"diff-spec.py: cannot read a spec: {error}")


def operations(spec):
    return {(m.upper(), p): op for p, item in spec["paths"].items() for m, op in item.items()}


old_ops, new_ops = operations(old), operations(new)
added = sorted(new_ops.keys() - old_ops.keys())
removed = sorted(old_ops.keys() - new_ops.keys())
changed = sorted(k for k in new_ops.keys() & old_ops.keys() if new_ops[k] != old_ops[k])
print(f"Operations: {len(old_ops)} -> {len(new_ops)} ({len(added)} added, {len(removed)} removed, {len(changed)} changed)")
for label, keys in (("ADDED", added), ("REMOVED", removed)):
    for method, path in keys:
        print(f"  {label} {method} {path}")
for key in changed:
    fields = sorted(f for f in new_ops[key].keys() | old_ops[key].keys() if new_ops[key].get(f) != old_ops[key].get(f))
    print(f"  CHANGED {key[0]} {key[1]}: {', '.join(fields)}")

# Models change without any operation changing (a new optional field, say).
old_models, new_models = old["components"]["schemas"], new["components"]["schemas"]
models = {
    "ADDED": sorted(new_models.keys() - old_models.keys()),
    "REMOVED": sorted(old_models.keys() - new_models.keys()),
    "CHANGED": sorted(k for k in new_models.keys() & old_models.keys() if new_models[k] != old_models[k]),
}
print(f"Models: {len(models['ADDED'])} added, {len(models['REMOVED'])} removed, {len(models['CHANGED'])} changed")
for label, names in models.items():
    for name in names:
        print(f"  {label} model {name}")
if old == new:
    print("Spec unchanged: nothing to update.")

# Every path string a hand-written wrapper streams from.
wrapped = {}
for file in sorted((root / "src" / "HiroAi").rglob("*.Streaming.cs")):
    for path in re.findall(r'"(/v1/[^"]*)"', file.read_text(encoding="utf-8")):
        wrapped.setdefault(path, file.name)

# Most SSE routes do not declare text/event-stream, so a /stream suffix counts too; chat
# completions streams on a body flag, so anything already wrapped counts as well.
streams = {
    (m, p) for (m, p), op in new_ops.items()
    if "text/event-stream" in json.dumps(op.get("responses", {})) or p.endswith("/stream") or p in wrapped
}
print("Streaming endpoints:")
for method, path in sorted(streams):
    if path not in wrapped:
        status = "NEEDS WRAPPER"
    elif (method, path) in old_ops and (
        new_ops[(method, path)].get("parameters") != old_ops[(method, path)].get("parameters")
        or new_ops[(method, path)].get("requestBody") != old_ops[(method, path)].get("requestBody")
    ):
        status = f"CHECK WRAPPER: parameters or body changed ({wrapped[path]})"
    else:
        status = f"wrapped ({wrapped[path]})"
    print(f"  {method} {path}: {status}")
gone = sorted(p for p in wrapped if p not in {path for _, path in new_ops})
for path in gone:
    print(f"  WRAPPER ORPHANED: {path} no longer exists ({wrapped[path]})")
