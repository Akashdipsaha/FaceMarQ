#!/bin/bash
# Builds the Windows download: dist/FaceMarq with server, web pages, database and scripts.
set -e
cd "$(dirname "$0")/.."
out=dist/FaceMarq
rm -rf "$out/server" "$out/postgres"
mkdir -p "$out"
dotnet publish src/FaceMarq.Server -c Release -r win-x64 --self-contained -p:DebugType=none -o "$out/server" -nologo -v q
[ -f web/public/models/yunet.onnx ] || node tools/get-models.ts
npm run build --silent
cp -r web/dist "$out/server/wwwroot"
cp -r node_modules/@embedded-postgres/windows-x64/native "$out/postgres"
cp deploy/windows/* "$out/"
echo "Ready: $out"
