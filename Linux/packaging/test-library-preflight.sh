#!/usr/bin/env bash
# Exercise the installed package against disposable data, never a real library.
set -euo pipefail
if [ "$#" -eq 0 ]; then set -- comicrack-linux; fi
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
python3 - "$tmp" <<'PY'
import json, pathlib, sys, uuid
root = pathlib.Path(sys.argv[1])
comic = root / "private-comic-title.cbz"
comic.write_bytes(b"fixture; preflight does not decode archives")
ids = [str(uuid.uuid4()) for _ in range(2)]
books = [
    {"Id": ids[0], "Path": str(comic), "Read": True,
     "LocalOverrides": {"Title": "private title"}, "Bookmarks": [0]},
    {"Id": ids[1], "Path": "unlinked:" + ids[1]},
]
for name, data in [
    ("valid.json", {"Books": books, "Lists": []}),
    ("missing.json", {"Books": [dict(books[0], Path=str(root / "private-missing.cbz"))], "Lists": []}),
    ("invalid.json", {"Books": [books[0], books[0]], "Lists": []}),
    ("scale.json", {"Books": [{"Id": str(uuid.uuid4()), "Path": "unlinked:" + str(i)} for i in range(50000)], "Lists": []}),
]:
    (root / name).write_text(json.dumps(data), encoding="utf-8")
PY
(cd "$tmp" && sha256sum *.json *.cbz > before.sha256)
"$@" --verify-library "$tmp/valid.json" > "$tmp/valid.out"
set +e
"$@" --verify-library "$tmp/missing.json" > "$tmp/missing.out" 2>"$tmp/missing.err"
missing_status=$?
"$@" --verify-library "$tmp/invalid.json" > "$tmp/invalid.out" 2>"$tmp/invalid.err"
invalid_status=$?
"$@" --verify-library > "$tmp/usage.out" 2>"$tmp/usage.err"
usage_status=$?
set -e
test "$missing_status" = 3
test "$invalid_status" = 2
test "$usage_status" = 2
timeout 120s "$@" --verify-library "$tmp/scale.json" > "$tmp/scale.out"
python3 - "$tmp" <<'PY'
import json, pathlib, sys
root = pathlib.Path(sys.argv[1])
valid = json.loads((root / "valid.out").read_text())
assert valid["schemaValid"] and valid["books"] == 2
assert valid["readBooks"] == valid["booksWithOverrides"] == valid["booksWithBookmarks"] == valid["unlinkedBooks"] == 1
assert valid["missingFiles"] == valid["inaccessiblePaths"] == 0
missing = json.loads((root / "missing.out").read_text())
assert missing["missingFiles"] == 1
scale = json.loads((root / "scale.out").read_text())
assert scale["books"] == scale["unlinkedBooks"] == 50000
for path in list(root.glob("*.out")) + list(root.glob("*.err")):
    content = path.read_text()
    assert "private" not in content and str(root) not in content, path.name
print("Packaged library preflight passed: valid, missing, corrupt, usage, privacy and 50,000 records.")
PY
(cd "$tmp" && sha256sum -c before.sha256)
