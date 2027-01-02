#!/bin/bash
# Makes dist/FaceMarQ-docker: a folder that runs FaceMarQ on any 64-bit server with Docker, without internet or source code there.
#   bash tools/package-docker.sh                 program only
#   bash tools/package-docker.sh --with-data     also takes along the data of the FaceMarQ in dist/FaceMarQ, which has to be running
#   bash tools/package-docker.sh --update        makes dist/FaceMarQ-update instead: a double-click there brings the new version to a server that runs FaceMarQ
#   bash tools/package-docker.sh --only-data     only fetches this data again, for example on the day of the move
# Compiles here and not inside Docker, because that needs far less memory.
set -e
cd "$(dirname "$0")/.."
out=dist/FaceMarQ-docker build=.cache/docker images='facemarq postgres:18-alpine caddy:2-alpine' files=
[ "$1" != --update ] || { out=dist/FaceMarQ-update images=facemarq files=files/; rm -rf "$out"; mkdir -p "$out/files"; }
export MSYS_NO_PATHCONV=1
if [ "$1" != --only-data ]; then
  # the same number as the version that the checks on GitHub publish
  number=1.0.$(git rev-list --count --first-parent HEAD)
  [ -z "$(git status --porcelain)" ] || echo "Note: there are changes that are not committed. The package has the number of the last commit, $number."
  rm -rf "$build" "$out/my-data" && mkdir -p "$build/app" "$out"
  dotnet publish src/FaceMarq.Server -c Release -r linux-x64 --self-contained -p:DebugType=none -p:InformationalVersion="$number ($(date +%Y-%m-%d))" -o "$build/app" -nologo -v q
  [ -f web/public/models/yunet.onnx ] || node tools/get-models.ts
  npm run build --silent
  cp -r web/dist "$build/app/wwwroot"
  echo "$number" >"$build/app/version"
  cp deploy/docker/run.sh "$build/"
  docker build -q --platform linux/amd64 -t facemarq -f deploy/docker/package/Dockerfile "$build"
  for i in postgres:18-alpine caddy:2-alpine; do docker image inspect $i >/dev/null 2>&1 || docker pull -q --platform linux/amd64 $i; done
  docker save $images | gzip -1 >"$out/images.tar.gz"
  cp deploy/docker/{Caddyfile,Caddyfile.http,.env.example} deploy/docker/package/{start.sh,start.ps1,device-ports.ps1,"Start on Windows.cmd"} "$out/$files"
  cp docs/docker.md "$out/${files}READ ME FIRST.md"
  cp docs/device-guide.md "$out/${files}Connect a device.md"
  # the image is ready there, so nothing has to be built
  sed '/^    build:$/,/^        VERSION:/d' deploy/docker/compose.yaml >"$out/${files}compose.yaml"
  [ -z "$files" ] || cp deploy/docker/package/update.ps1 "deploy/docker/package/Update FaceMarQ.cmd" "$out/"
fi

if [ -n "$1" ] && [ "$1" != --update ]; then
  data=dist/FaceMarQ/data
  mkdir -p "$out/my-data"
  PGPASSWORD=$(tr -d '\r\n' <"$data/database.txt") docker run --rm -e PGPASSWORD postgres:18-alpine \
    pg_dump -h host.docker.internal -p "$(tr -d '\r\n' <"$data/database-port.txt")" -U facemarq -Fc facemarq >"$out/my-data/new.dump"
  mv "$out/my-data/new.dump" "$out/my-data/database.dump"
  tar cf "$out/my-data/files.tar" -C "$data" facemarq.key files
fi
echo "Ready: $out"
