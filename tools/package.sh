#!/bin/bash
# Builds the Windows download: dist/FaceMarq with server, web pages, database and scripts.
set -e
cd "$(dirname "$0")/.."
out=dist/FaceMarq
rm -rf "$out/server" "$out/postgres"
mkdir -p "$out"
# the date tells people that an update has arrived: Setup, System shows it
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props) ($(date +%Y-%m-%d))"
dotnet publish src/FaceMarq.Server -c Release -r win-x64 --self-contained -p:DebugType=none -p:PublishReadyToRun=true -p:InformationalVersion="$version" -o "$out/server" -nologo -v q
[ -f web/public/models/yunet.onnx ] || node tools/get-models.ts
npm run guide --silent
npm run build --silent
cp -r web/dist "$out/server/wwwroot"
cp -r node_modules/@embedded-postgres/windows-x64/native "$out/postgres"
# a fresh Windows does not have the C++ runtime the database needs
for f in vcruntime140 vcruntime140_1 msvcp140; do cp "$SYSTEMROOT/System32/$f.dll" "$out/postgres/bin/"; done
rm -f "$out"/*.cmd "$out/facemarq.ps1"
cp deploy/windows/* "$out/"
mkdir -p "$out/guides" && cp docs/install.md docs/switch-over.md "$out/guides/"
cp web/public/guide.html "$out/Read me first.html"
echo "Ready: $out"
