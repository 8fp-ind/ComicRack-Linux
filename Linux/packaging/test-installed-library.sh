#!/usr/bin/env bash
# Disposable package acceptance fixture. Run as an ordinary test user.
set -euo pipefail
: "${XDG_DATA_HOME:?Set an isolated absolute XDG_DATA_HOME}"
root="$XDG_DATA_HOME"
case "$root" in /*) ;; *) echo "Absolute fixture path required" >&2; exit 2;; esac
case "${1:-}" in
prepare)
  mkdir -p "$root"
  test ! -e "$root/comicrack-linux"
  test ! -e "$root/.comicrack-package-test"
  python3 - "$root" <<'PY'
import base64, json, pathlib, sys, uuid, zipfile
root = pathlib.Path(sys.argv[1])
data = root / "comicrack-linux"
data.mkdir()
comic = root / "fixture.cbz"
page = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAABgAAAAgCAIAAACHPC9vAAAAJ0lEQVR4nGOUjNrCQA3ARBVTRg0aNWjUoFGDRg0aNWjUoFGDBtwgAK68AWcr1CRtAAAAAElFTkSuQmCC")
with zipfile.ZipFile(comic, "x") as archive:
    for i in range(3):
        archive.writestr(f"page{i+1}.png", page)
book, fileless, reading_list = (str(uuid.uuid4()) for _ in range(3))
title = "Saved fixture title"
snapshot = {"Books": [
    {"Id": book, "Path": str(comic), "Series": "Package acceptance fixture", "Number": "1",
     "Title": title, "Read": True, "LastPage": 1, "FurthestPageRead": 2, "OpenedCount": 4,
     "Bookmarks": [1], "Metadata": {"PageCount": "3", "Title": title}, "LocalOverrides": {"Title": title}},
    {"Id": fileless, "Path": "unlinked:" + fileless, "Series": "Package acceptance fixture", "Number": "2"}],
    "Lists": [{"Id": reading_list, "Name": "Saved reading list", "BookIds": [book]}]}
(data / "library.json").write_text(json.dumps(snapshot), encoding="utf-8")
(root / ".comicrack-package-test").write_text("disposable fixture", encoding="utf-8")
PY
  (cd "$root" && sha256sum comicrack-linux/library.json fixture.cbz > fixture.sha256)
  ;;
check)
  test -f "$root/.comicrack-package-test"
  (cd "$root" && sha256sum -c fixture.sha256)
  timeout 90s xvfb-run -a comicrack-linux --smoke-loaded-library
  (cd "$root" && sha256sum -c fixture.sha256)
  timeout 30s comicrack-linux --verify-library "$root/comicrack-linux/library.json"
  ;;
preserved)
  test -f "$root/.comicrack-package-test"
  (cd "$root" && sha256sum -c fixture.sha256)
  ;;
*) echo "Usage: $0 prepare|check|preserved" >&2; exit 2;;
esac
