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
Name=ComicRack Linux Preview
Exec=ComicRack.Linux
Icon=comicrack-linux
Type=Application
Categories=Graphics;Viewer;
Terminal=false
EOF
cat > "$work/AppDir/comicrack-linux.svg" <<'EOF'
<svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">
<rect x="8" y="8" width="240" height="240" rx="44" fill="#26344a"/>
<path d="M45 58h78l5 12 5-12h78v137h-78l-5 12-5-12H45z" fill="#f0f3f7"/>
<path d="M128 70v137M60 88h48M60 107h48M60 126h48M148 88h48M148 107h48M148 126h48" fill="none" stroke="#3874b9" stroke-width="8"/>
</svg>
EOF
ln -s comicrack-linux.svg "$work/AppDir/.DirIcon"
curl --fail --location --retry 3 -o "$work/appimagetool" https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
curl --fail --location --retry 3 -o "$work/runtime" https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
printf '%s  %s\n' ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0 "$work/appimagetool" | sha256sum -c -
printf '%s  %s\n' 2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d "$work/runtime" | sha256sum -c -
chmod 755 "$work/appimagetool"
(cd "$work" && ./appimagetool --appimage-extract >/dev/null)
ARCH=x86_64 "$work/squashfs-root/AppRun" --runtime-file "$work/runtime" "$work/AppDir" "$output"
chmod 755 "$output"
