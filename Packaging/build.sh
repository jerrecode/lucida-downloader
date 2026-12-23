#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p dist/cache
bash Packaging/codecs.sh
dotnet restore --locked-mode
for os in linux win; do
  rid=$os-x64
  archive=node-$rid-24.24.0.tgz
  if ! test -f dist/cache/$archive; then (cd dist/cache && npm pack node-$rid@24.24.0 --ignore-scripts --silent); fi
  (cd dist/cache && grep " $archive" ../../Packaging/nodes.sha256 | sha256sum -c -)
  dest=dist/$os
  rm -rf "$dest"
  dotnet publish --no-restore -c Release -r $rid --self-contained -p:UseSharedCompilation=false -o "$dest"
  tar xzf dist/cache/$archive --strip-components=2 -C "$dest/Bridge" package/bin
  mkdir -p "$dest/Tools" "$dest/Packaging"
  cp Packaging/icon.ico "$dest/Packaging/"
  if [ "$os" = win ];then cp dist/codecs/win/ffmpeg.exe "$dest/Tools/"; else cp dist/codecs/linux/ffmpeg "$dest/Tools/"; fi
  cp -r Notices LICENSE README.md "$dest/"
  chmod -R a+rX "$dest"
done
dist/linux/Bridge/node --test Tests/*.test.mjs | tee dist/archive-checks.txt
dist/linux/lucida-downloader --self-test | tee dist/checks.txt
rm -f dist/lucida-downloader-1.0.0-win-x64.zip
(cd dist/win && zip -q -r -3 ../lucida-downloader-1.0.0-win-x64.zip .)
(cd dist/win
find . -type f -printf '%P\n'|sed 's|/|\\|g;s|^|Delete "$INSTDIR\\|;s|$|"|' 
find . -mindepth 1 -depth -type d -printf '%P\n'|sed 's|/|\\|g;s|^|RMDir "$INSTDIR\\|;s|$|"|'
) > dist/remove.nsh
makensis -V2 Packaging/installer.nsi
tar czf dist/lucida-downloader-1.0.0-linux-x64.tar.gz --transform='s,^linux,lucida-downloader,' -C dist linux
pkg=dist/debian
rm -rf "$pkg"
mkdir -p "$pkg"/{opt,DEBIAN,usr/share/applications,usr/share/icons/hicolor/256x256/apps}
cp -r dist/linux "$pkg/opt/lucida-downloader"
cp Packaging/lucida-downloader.desktop "$pkg/usr/share/applications/"
cp Packaging/icon.png "$pkg/usr/share/icons/hicolor/256x256/apps/lucida-downloader.png"
cat > "$pkg/DEBIAN/control" <<'CONTROL'
Package: lucida-downloader
Version: 1.0.0
Architecture: amd64
Maintainer: lucida-downloader contributors <lucida-downloader@example.invalid>
Section: sound
Priority: optional
Depends: libc6 (>= 2.36), libgcc-s1, libstdc++6, libx11-6, libice6, libsm6, libxext6, libxrender1, libxrandr2, libxi6, libxcursor1, libfontconfig1, libfreetype6, libssl3t64 | libssl3, libicu78 | libicu76 | libicu74 | libicu72, zlib1g, libglib2.0-0t64 | libglib2.0-0, libdbus-1-3, libkrb5-3, xdg-utils, ca-certificates
Description: Desktop manager for authorized music downloads and local audio libraries
CONTROL
dpkg-deb --root-owner-group -Zgzip -z3 --build "$pkg" dist/lucida-downloader-1.0.0-amd64.deb
