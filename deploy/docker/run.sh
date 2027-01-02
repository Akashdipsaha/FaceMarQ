#!/bin/sh
# Runs the newest FaceMarQ: the one in this image, or the one that the Update button has put into /data/app.
# A new version gets one try. If it ends or says nothing for ten minutes, the one before comes back.
#   next      this version was brought in and is to be tried
#   trying    this one is being tried. The program renames the file to "current" as soon as it works
#   current   this one works
#   previous  this one worked before, for "facemarq go-back"
#   failed    this one did not
#   left      somebody went back from this one on the page System, which does the same as "facemarq go-back"
a=/data/app
image=$(cat /app/version)
newer() { [ "$1" != "$2" ] && [ "$(printf '%s\n%s\n' "$1" "$2" | sort -V | tail -n 1)" = "$1" ]; }
pick() {
  home=/app
  v=$(cat $a/current 2>/dev/null)
  # an image that was brought in by hand may be the newer one
  if [ -n "$v" ] && [ -x "$a/$v/FaceMarq.Server" ] && newer "$v" "$image"; then home=$a/$v; fi
}
if [ "$1" = go-back ]; then
  if [ -f $a/previous ]; then mv $a/previous $a/current; else rm -f $a/current; fi
  rm -f $a/next $a/trying
  pick
  echo "FaceMarQ will use version $(cat "$home/version") after the next start."
  exit
fi
pick
if [ $# -gt 0 ]; then exec "$home/FaceMarq.Server" "$@"; fi

stop= pid=
trap 'stop=1; [ -z "$pid" ] || kill -TERM "$pid" 2>/dev/null' TERM INT
run() {
  "$home/FaceMarq.Server" &
  pid=$!
  [ -z "$stop" ] || kill -TERM "$pid"
  # a signal ends "wait" before the program has ended
  while kill -0 "$pid" 2>/dev/null; do wait "$pid"; code=$?; done
  pid=
}

# the power went off during the try
[ ! -f $a/trying ] || mv $a/trying $a/next
# meanwhile a newer image was brought in by hand
if [ -f $a/next ] && ! newer "$(cat $a/next)" "$image"; then rm $a/next; fi
while :; do
  if [ -f $a/next ]; then
    v=$(cat $a/next)
    mv $a/next $a/trying
    home=$a/$v
    # a power cut soon after must not leave half of it on the disk
    sync
    echo "FaceMarQ: trying version $v"
    (
      n=0
      while [ -f $a/trying ] && [ $n -lt "${FACEMARQ_TRY_SECONDS:-600}" ]; do sleep 1; n=$((n + 1)); done
      # everything of this version, this script goes on
      [ ! -f $a/trying ] || pkill -KILL -f "^$home/FaceMarq.Server"
    ) &
    guard=$!
    run
    kill $guard 2>/dev/null
    if [ -f $a/trying ]; then
      if [ -n "$stop" ]; then mv $a/trying $a/next; exit 0; fi
      echo "FaceMarQ: version $v did not start, the one before comes back"
      mv $a/trying $a/failed
      pick
      continue
    fi
  else
    run
  fi
  if [ -z "$stop" ] && [ -f $a/next ]; then continue; fi
  exit "$code"
done
