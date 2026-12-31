#!/bin/sh
# Starts FaceMarQ on a Linux server with Docker. Run it again after copying a new version: the data stays.
#   sh start.sh                 asks for the address of this server
#   sh start.sh 192.0.2.10      uses this address or name
set -e
cd "$(dirname "$0")"
say() { printf '\n%s\n' "$*"; }
stop() { say "$*" >&2; exit 1; }
command -v docker >/dev/null || stop "Docker is not installed on this server. Install Docker Engine with the compose plugin first."
docker info >/dev/null 2>&1 || stop "Docker does not answer. Start it, or run this again with: sudo sh start.sh"
docker compose version >/dev/null 2>&1 || stop "The compose plugin of Docker is missing. Install the package docker-compose-plugin."

if [ ! -f .env ] || [ -n "$1" ]; then
  host=$1
  if [ -z "$host" ]; then
    guess=$(hostname -I 2>/dev/null | cut -d' ' -f1)
    printf 'Address or name of this server, as people type it into the browser [%s]: ' "$guess"
    read -r host || true
    host=${host:-$guess}
  fi
  case $host in '' | *[!A-Za-z0-9.-]*) stop "This is not an address: \"$host\". Enter only the number or the name, for example 192.0.2.10." ;; esac
  if [ -f .env ]; then cp .env .env.before; else
    # the volume has the password of its first start; a new one would lock FaceMarQ out
    docker volume inspect facemarq_db >/dev/null 2>&1 && stop "FaceMarQ has run here before, but its file .env is missing. Copy it into this folder from the old one."
    (umask 077 && sed "s/^FACEMARQ_DB_PASSWORD=.*/FACEMARQ_DB_PASSWORD=$(od -An -tx1 -N24 /dev/urandom | tr -d ' \n')/" .env.example >.env.before)
  fi
  (umask 077 && sed "s/^FACEMARQ_HOST=.*/FACEMARQ_HOST=$host/" .env.before >.env)
  rm .env.before
fi
value() { sed -n "s/^$1=//p" .env | tr -d '\r'; }
host=$(value FACEMARQ_HOST) web=$(value FACEMARQ_WEB_PORT) device=$(value FACEMARQ_DEVICE_PORT)

say "Loading FaceMarQ (about a minute) …"
# an update lies beside the first version; the newest is loaded last and counts
for i in $(ls -tr ./*.tar.gz); do docker load -q -i "$i"; done
mkdir -p backups certs
[ ! -d my-data ] || chmod -R go-rwx my-data 2>/dev/null || true
docker compose up -d --wait db

if [ -f my-data/database.dump ]; then
  tables=$(docker compose exec -T db psql -U facemarq -Atc "select count(*) from pg_tables where schemaname not in ('pg_catalog','information_schema')")
  if [ "$tables" = 0 ]; then
    say "Bringing in the data that came along …"
    # the database last and in one piece: if anything breaks off, the next start does all of it again
    docker compose run --rm --no-deps -T --user root --entrypoint sh server -c 'tar xf - -C /data && chown -R app /data && chmod 600 /data/facemarq.key' <my-data/files.tar
    docker compose exec -T db pg_restore -U facemarq -d facemarq --no-owner --exit-on-error --single-transaction <my-data/database.dump
  else
    say "There is data on this server already, so the folder my-data was not used."
  fi
fi

docker compose up -d --remove-orphans
# a new Caddyfile or certificate is read only at a start
docker compose restart web
printf '\nStarting '
n=0
until docker compose exec -T web wget -qO- http://server:5080/health >/dev/null 2>&1; do
  n=$((n + 1))
  [ $n -lt 90 ] || stop "FaceMarQ did not start. The reason is in: docker compose logs server"
  printf .
  sleep 2
done
docker compose cp web:/data/caddy/pki/authorities/local/root.crt "FaceMarQ certificate.crt" >/dev/null 2>&1 && chmod 644 "FaceMarQ certificate.crt" || true
cat >"FaceMarQ addresses.txt" <<TEXT
FaceMarQ
  In the browser      https://$host:$web
  Tablets as kiosks   https://$host:$web/kiosk
  On the devices      Server IP $host   Command port $device   Heartbeat port $device
TEXT
say "$(cat "FaceMarQ addresses.txt")"
if docker compose exec -T web wget -qO- http://server:5080/api/auth/state 2>/dev/null | grep -q '"needsSetup":true'; then
  code=$(docker compose logs server 2>/dev/null | sed -n 's/.*first account: \([A-Z0-9]*\).*/\1/p' | tail -1)
  say "Open the first address and create your administrator account. Setup code: $code"
fi
[ ! -d my-data ] || say "Sign in and check that everything is there. Then delete the folder my-data, here and on the stick: it holds the key to the faces."
