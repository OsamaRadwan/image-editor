#!/bin/bash
# Run inside a fresh x86_64 test system. Only the private desktop needs root to start.
set -euo pipefail
export LC_ALL=C.UTF-8
qa=/var/tmp/ie-check
cd "$qa"
grep -qx 'Image Editor disposable package tests' allow-disposable-appimage-test
pkg=ImageEditor-1.0.0-x86_64.AppImage
if [[ $1 != user ]]; then
    [[ $EUID == 0 && $(uname -m) == x86_64 && ( $1 == x11 || $1 == wayland ) ]] || exit 90
    test ! -e /usr/bin/image-editor
    test ! -e /usr/share/dotnet
    test -c /dev/fuse
    sha256sum -c SHA256SUMS.txt
    . /etc/os-release
    echo "OS $PRETTY_NAME"
    uname -r
    # No host desktop, user files, session bus, clipboard or network access.
    unshare --mount --net --pid --fork --kill-child --propagation private /bin/bash -ec '
        mount -t tmpfs -o mode=1777,size=768m tmpfs /tmp
        mkdir -m 1777 /tmp/.X11-unix
        install -d -o editor -g editor -m 0700 /tmp/xdg-editor /tmp/home
        touch /tmp/ie-offline-test
        exec runuser -u editor -- env -i PATH=/usr/bin:/bin HOME=/tmp/home USER=editor LOGNAME=editor \
            LANG=C.UTF-8 XDG_RUNTIME_DIR=/tmp/xdg-editor DISPLAY=:93 GDK_BACKEND=x11 \
            XDG_SESSION_TYPE="$1" GSETTINGS_BACKEND=memory DOTNET_EnableDiagnostics=0 \
            DOTNET_PROCESSOR_COUNT=4 LP_NUM_THREADS=2 dbus-run-session -- \
            /bin/bash /var/tmp/ie-check/appimage_lifecycle.sh user
    ' appimage-test "$1"
    exit 0
fi

[[ $(id -un) == editor && $DISPLAY == :93 && $HOME == /tmp/home && -f /tmp/ie-offline-test ]] || exit 91
awk -F: 'NR > 2 && $1 !~ /^ *lo$/ {exit 1}' /proc/net/dev
if command -v dotnet || command -v image-editor; then exit 92; fi
echo "PASS offline desktop uid=$(id -u) session=$XDG_SESSION_TYPE without installed app or .NET"
if [[ $XDG_SESSION_TYPE == wayland ]]; then
    export WAYLAND_DISPLAY=wayland-editor
    renderer=--renderer=pixman
    if ! weston --help 2>&1 | grep -F -- '--renderer=' >/dev/null; then renderer=--use-pixman; fi
    weston --no-config --backend=headless "$renderer" --width=1440 --height=900 \
        --idle-time=0 --socket="$WAYLAND_DISPLAY" >/tmp/weston.log 2>&1 &
    for i in {1..100}; do
        if [[ -S $XDG_RUNTIME_DIR/$WAYLAND_DISPLAY ]]; then break; fi
        sleep .1
    done
    test -S "$XDG_RUNTIME_DIR/$WAYLAND_DISPLAY" || { tail /tmp/weston.log; exit 93; }
    Xwayland "$DISPLAY" -geometry 1440x900 -shm -nolisten tcp -noreset >/tmp/display.log 2>&1 &
else
    Xvfb "$DISPLAY" -screen 0 1440x900x24 -nolisten tcp -noreset >/tmp/display.log 2>&1 &
fi
displaypid=$!
for i in {1..100}; do
    if [[ -S /tmp/.X11-unix/X93 ]]; then break; fi
    sleep .1
done
test -S /tmp/.X11-unix/X93 && kill -0 "$displaypid" || { tail /tmp/display.log; exit 94; }

cd "$HOME"
project="my work صور.imedproj"
program="./Applications صور/My Editor.AppImage"
mkdir -p "Applications صور" .config/image-editor .local/share/image-editor/Drafts
cp "$qa/preview.imedproj" "$project"
cp "$qa/edges.png" "existing export.png"
echo '"Dark"' >.config/image-editor/appearance.json
echo 'keep' >.local/share/image-editor/Drafts/keep
printf '[Default Applications]\nimage/png=prior.desktop\n' >.config/mimeapps.list
sha256sum "$project" "existing export.png" .config/mimeapps.list .config/image-editor/appearance.json \
    .local/share/image-editor/Drafts/keep >/tmp/known.sha256
cp "$qa/$pkg" "$program"
chmod +x "$program"
test "$("$program" --appimage-offset)" = 944632
timeout 90 "$program" --smoke-test "$project"
ln -s "$program" "./launch link"
timeout 90 "./launch link" --software --smoke-test "$qa/cross.imedproj"
echo 'PASS direct and symlink launch with normal and software graphics'
timeout 100 python3 -B "$qa/package_desktop.py" --appimage
timeout 90 "$program" --appimage-extract-and-run --smoke-test "$qa/cross.imedproj"
echo 'PASS extract-and-run fallback'
if grep -F '/.mount_' /proc/self/mountinfo; then exit 95; fi
cmp "$qa/$pkg" "$program"
unlink "$program"
test ! -e "./launch link"
sha256sum --quiet -c /tmp/known.sha256
test ! -e .local/share/applications/io.github.OsamaRadwan.ImageEditor.desktop
echo 'PASS file removal, project, export, preferences, recovery draft and default application retained'
