#!/usr/bin/env bash
set -euo pipefail
publish="$(realpath "${1:?published application directory required}")"
output="$(realpath -m "${2:?output AppImage path required}")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/AppDir/usr/lib/comicrack-linux" "$(dirname "$output")"
cp -a "$publish/." "$work/AppDir/usr/lib/comicrack-linux/"
cat > "$work/AppDir/AppRun" <<'EOF'
#!/bin/sh
HERE="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
exec "$HERE/usr/lib/comicrack-linux/ComicRack.Linux" "$@"
EOF
chmod 755 "$work/AppDir/AppRun"
cat > "$work/AppDir/comicrack-linux.desktop" <<'EOF'
[Desktop Entry]
Name=ComicRack Linux (1.0 RC)
Exec=ComicRack.Linux %F
MimeType=application/vnd.comicbook+zip;application/vnd.comicbook-rar;application/x-cbz;application/x-cbr;application/x-cb7;application/x-cbt;
Icon=comicrack-linux
Type=Application
Categories=Graphics;Viewer;
Terminal=false
EOF
cp "$(dirname "${BASH_SOURCE[0]}")/comicrack-linux.svg" "$work/AppDir/comicrack-linux.svg"
ln -s comicrack-linux.svg "$work/AppDir/.DirIcon"
curl --fail --location --retry 3 -o "$work/appimagetool" https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
curl --fail --location --retry 3 -o "$work/runtime" https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
printf '%s  %s\n' ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0 "$work/appimagetool" | sha256sum -c -
printf '%s  %s\n' 2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d "$work/runtime" | sha256sum -c -
chmod 755 "$work/appimagetool"
(cd "$work" && ./appimagetool --appimage-extract >/dev/null)
ARCH=x86_64 "$work/squashfs-root/AppRun" --runtime-file "$work/runtime" "$work/AppDir" "$output"
chmod 755 "$output"
