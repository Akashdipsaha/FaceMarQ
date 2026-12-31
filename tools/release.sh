#!/bin/bash
# Makes what the Update button downloads, out of the image "facemarq": bash tools/release.sh <folder>
#   FaceMarQ-linux-x64.tar.gz   the program
#   version.json                its number, size, checksum and what is new
set -e
cd "$(dirname "$0")/.."
out=$1
mkdir -p "$out"
export MSYS_NO_PATHCONV=1
docker run --rm --entrypoint tar facemarq cf - --owner=0 --group=0 -C /app . | gzip -6 >"$out/FaceMarQ-linux-x64.tar.gz"
version=$(docker run --rm --entrypoint cat facemarq /app/version)
sha=$(sha256sum "$out/FaceMarQ-linux-x64.tar.gz" | cut -d' ' -f1)
git log --first-parent -30 --format=%s | node -e '
  const [version, sha256, out, count] = process.argv.slice(1)
  const fs = require("node:fs")
  const news = fs.readFileSync(0, "utf8").trim().split("\n").map((text, i) => ({ version: `1.0.${count - i}`, text }))
  fs.writeFileSync(`${out}/version.json`, JSON.stringify({ version, size: fs.statSync(`${out}/FaceMarQ-linux-x64.tar.gz`).size, sha256, news }, null, 1))
' "$version" "$sha" "$out" "$(git rev-list --count --first-parent HEAD)"
echo "Ready: $out, version $version"
