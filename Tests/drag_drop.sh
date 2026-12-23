#!/bin/bash
set -eu
# Run inside an isolated 1280x800 Xvfb display with no window manager.
set -- "$$" "${1:?executable required}"
export HOME=$(mktemp -d)
export XDG_DATA_HOME=$HOME
mkdir -p $HOME/lucida-downloader
link=https://open.spotify.com/playlist/public-test
echo '[{"url":"https://open.spotify.com/track/1","title":"Test song","artists":[{"name":"Local"}],"audioUrl":"http://127.0.0.1:18154/note.flac"},{"url":"https://open.spotify.com/playlist/public-test","type":"playlist","tracks":["https://open.spotify.com/track/1"]}]' >$HOME/lucida-downloader/catalog.json
"$2" >"$HOME"/dlog$1 2>&1 &
app=$!
python3 -m http.server 18154 --bind 127.0.0.1 --directory Tests/Audio > "$HOME"/http$1 2>&1 &
web=$!
sleep 4
/usr/bin/python3 Tests/drag_source.py "$link" &
src=$!
trap 'kill $src $web $app 2>/dev/null || true' EXIT
sleep 1
xprop -id $(xdotool search --onlyvisible --name lucida-downloader|head -1) XdndAware XdndProxy WM_STATE
xdotool search --name "Test source" windowfocus;xdotool mousemove 51 46; sleep .3; xdotool mousedown 1; sleep .2
for i in 80 110 150 220 290 360 420 480 530 580;do xdotool mousemove $i $((i/2)) ;sleep .10;done
sleep 1
xdotool mouseup 1
sleep 4
import -window root "$HOME"/dd$1.png
xwininfo -root -tree|grep -E 'Review|Add links|Music manager'
xdotool search --onlyvisible --name 'Review ' windowfocus
xdotool mousemove 311 610 click 1
sleep 3
import -window root "$HOME"/dddone$1.png
find "$HOME/Downloads" -type f
test "$(find "$HOME/Downloads" -name '*.flac' |wc -l)" = 1
python3 - "$HOME" <<'PY'
from pathlib import Path
import sys
def frames(f):
    b=f.read_bytes()
    assert b[:4]==b"fLaC"
    pos=4
    while True:
        last=b[pos]&0x80
        pos+=4+int.from_bytes(b[pos+1:pos+4],"big")
        if last:return b[pos:]
assert frames(Path("Tests/Audio/note.flac"))==frames(next((Path(sys.argv[1])/"Downloads").glob("*.flac")))
PY
echo 'PASS drag playlist and verified audio'
xdotool search --onlyvisible --name 'Music manager' windowfocus key ctrl+n
sleep 1
import -window root "$HOME"/ddadd$1.png
