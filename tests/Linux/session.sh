#!/bin/sh
. /qa/flags
export IE_LIMITED_FS=/mnt/small IE_FIXTURES=/opt/fixtures
ls /usr/lib/locale
/usr/lib64/ld-linux-x86-64.so.2 --list /usr/lib/x86_64-linux-gnu/dri/swrast_dri.so 2>&1 | grep -Ei 'missing|not found|error'
echo "$HOME" "$(id -u)" "$XDG_RUNTIME_DIR"
if [ "$RUN" = displays ] && [ "$SESSION" = x11 ]; then
    xrandr --query | head -n 25
    xrandr --newmode "1000x720" 58.50 1000 1056 1160 1320 720 723 733 741 -hsync +vsync
    xrandr --addmode DUMMY1 1000x720
    xrandr --output DUMMY0 --primary --mode 1024x768 --output DUMMY1 --mode 1000x720 --right-of DUMMY0 || exit 61
elif [ "$SESSION" = remote ]; then
    Xvfb :9 -screen 0 1640x1040x24 -ac -nolisten tcp -noreset >/tmp/viewer-x.log 2>&1 &
    Xtigervnc :7 -geometry 1440x900 -depth 24 -ac -noreset -nolisten tcp -rfbport -1 -localhost yes \
        -rfbunixpath "$XDG_RUNTIME_DIR/desktop.sock" -rfbunixmode 0600 -SecurityTypes None >/tmp/x.log 2>&1 &
    sleep 1
    DISPLAY=:9 IE_DISPOSABLE=yes python3 /qa/scenario_remote.py >/tmp/viewer.log 2>&1 &
    viewerpid=$!
    sleep 2
    head -c 1200 /tmp/x.log
    head -c 760 /tmp/viewer.log
    kill -0 "$viewerpid" || exit 62
    test -s /tmp/received || exit 63
else
    Xvfb :7 -screen 0 1440x900x24 -ac -nolisten tcp -noreset >/tmp/x.log 2>&1 &
fi
sleep 1
head -c 400 /tmp/x.log
xdpyinfo | head -n 3
gnome-shell --version
mutter --version
Xwayland -version 2>&1 | head -n 3
python3 -c 'import gi,pyatspi; print("AT-SPI loaded")'
orca --version
if [ "$SESSION" = x11 ] || [ "$SESSION" = remote ]; then
    gnome-shell --x11 --replace >/tmp/gnome.log 2>&1 &
elif [ "$SESSION" = xwayland ]; then
    export MUTTER_DEBUG_DUMMY_MODE_SPECS=1440x900
    if [ "$RUN" = displays ]; then
        export MUTTER_DEBUG_NUM_DUMMY_MONITORS=2
        unset MUTTER_DEBUG_DUMMY_MODE_SPECS
    fi
    if [ "$RUN" = scale ]; then
        export GSETTINGS_BACKEND=keyfile MUTTER_DEBUG_NUM_DUMMY_MONITORS=2
        export MUTTER_DEBUG_DUMMY_MODE_SPECS=1920x1200
        gsettings set org.gnome.mutter experimental-features "['scale-monitor-framebuffer']" || exit 66
        gsettings get org.gnome.mutter experimental-features
    fi
    if [ "$RUN" = readiness ]; then
        # Force at least one failed lookup. This exercises the startup race in
        # a separate process and is never part of a measured benchmark.
        echo 'Delaying nested desktop by two seconds'
        (sleep 2 && exec gnome-shell --nested --wayland --wayland-display=wayland-0) >/tmp/gnome.log 2>&1 &
    else
        gnome-shell --nested --wayland --wayland-display=wayland-0 >/tmp/gnome.log 2>&1 &
    fi
fi
shellpid=$!
if [ "$RUN" != readiness ]; then sleep 6; fi
tail -c 2350 /tmp/gnome.log
if [ "$SESSION" = xwayland ]; then
    unset GDK_BACKEND
    # A socket and an authority file can appear before Mutter accepts clients.
    # Wait for both the outer seat and the nested window manager before testing.
    attempt=0
    while :; do
        auth=$(find "$XDG_RUNTIME_DIR" -name '*Xwaylandauth*' | head -n 1)
        if [ -s "$auth" ] && xwininfo -root -tree | grep -q '"gnome-shell"' &&
           DISPLAY=:0 XAUTHORITY="$auth" timeout 3 xprop -root _NET_SUPPORTING_WM_CHECK 2>/dev/null | grep -q 'window id #'; then
            echo "Nested desktop ready after $attempt additional checks"
            break
        fi
        if ! kill -0 "$shellpid" || [ "$attempt" -ge 25 ]; then
            echo 'Nested desktop unavailable before launch'
            tail -c 2000 /tmp/gnome.log
            exit 67
        fi
        attempt=$((attempt+1))
        sleep 1
    done
    if [ "$RUN" = readiness ] && [ "$attempt" -eq 0 ]; then exit 68; fi
    # Give the nested compositor a real keyboard/pointer seat on the host Xvfb screen.
    # XSetInputFocus on an XWayland client bypasses Mutter and does not move the seat.
    echo OUTER
    xwininfo -root -tree | head -n 14
    for xid in $(xwininfo -root -tree | awk '/"gnome-shell"/ { print $1 }'); do
        echo "Host window $xid"
        xwininfo -id "$xid" | grep -iE 'Map State|Width:|Height:'
        xdotool windowmap "$xid" windowfocus "$xid" mousemove --window "$xid" 512 338
        echo "Focused host window $(xdotool getwindowfocus)"
        xdotool key Escape
        break
    done
    ls -al "$XDG_RUNTIME_DIR" | head -n 30
    export XAUTHORITY="$auth"
    export XDG_SESSION_TYPE=wayland WAYLAND_DISPLAY=wayland-0 DISPLAY=:0
fi
echo WM
xprop -root _NET_SUPPORTING_WM_CHECK
ls /tmp/.X11-unix
if [ "$RUN" = displays ]; then
    export IE_DISPOSABLE=yes GDK_BACKEND=x11 PYTHONUTF8=1
    dbus-update-activation-environment DISPLAY XAUTHORITY XDG_SESSION_TYPE GDK_BACKEND
    dbus-send --session --type=method_call --print-reply --dest=org.a11y.Bus /org/a11y/bus org.freedesktop.DBus.Properties.Set string:org.a11y.Status string:IsEnabled variant:boolean:true >/dev/null
    xrandr --listmonitors
    exec python3 /qa/scenario_displays.py
fi
if [ "$RUN" = deb ]; then
    export IE_DISPOSABLE=yes GDK_BACKEND=x11 PYTHONUTF8=1
    if [ -n "$XAUTHORITY" ]; then cp "$XAUTHORITY" /tmp/ie-ready/auth || exit 74; fi
    touch /tmp/ie-ready/screen
    count=0
    while [ ! -f /tmp/ie-ready/launch ]; do
        [ "$count" -lt 210 ] || exit 75
        sleep 1
        count=$((count + 1))
    done
    python3 /qa/scenario_package.py || { touch /tmp/ie-ready/failed; exit 76; }
    touch /tmp/ie-ready/done
    exit 0
fi
if [ "$RUN" = package ]; then
    export IE_DISPOSABLE=yes
    exec /bin/sh /qa/package.sh
fi
if [ "$RUN" = extended ] || [ "$RUN" = sustained ] || [ "$RUN" = allocator ]; then
    cd /opt/test || exit 54
    if [ -n "${IE_TEST_MAP_BYTES:-}" ]; then
        echo "Allocator trial MALLOC_MMAP_THRESHOLD_=$IE_TEST_MAP_BYTES"
        export MALLOC_MMAP_THRESHOLD_="$IE_TEST_MAP_BYTES"
    fi
    limit=1080
    if [ "$RUN" = allocator ]; then limit=1800; fi
    timeout "$limit" ./Editor.Tests --benchmark "--$RUN-use" || exit 55
    kill -0 "$shellpid" || exit 37
    exit 0
fi
if [ "$RUN" = launch ]; then
    python3 /qa/scenario_benchmark.py || exit 36
    if [ "$SESSION" != xvfb ]; then kill -0 "$shellpid" || exit 37; fi
    exit 0
fi
if [ "$RUN" = benchmark ] || [ "$RUN" = bench48 ] || [ "$RUN" = profile ]; then
    if [ "$SESSION" = remote ]; then
        # Keep the session out of the initial GNOME overview. The benchmark
        # window opts out of task switching and might be hidden by that view.
        test "$DISPLAY" = :7 && test -S "$XDG_RUNTIME_DIR/desktop.sock" || exit 72
        xdotool key Escape || exit 73
        sleep 1
        before=$(cat /tmp/received)
    fi
    python3 /qa/scenario_benchmark.py || exit 36
    if [ "$SESSION" = remote ]; then
        kill -0 "$viewerpid" || exit 64
        sleep 1
        after=$(cat /tmp/received)
        tail -c 450 /tmp/viewer.log
        echo "REMOTE changed screenshots received $((after-before))"
        test "$((after-before))" -ge 5 || exit 65
    fi
    if [ "$SESSION" != xvfb ]; then kill -0 "$shellpid" || exit 37; fi
    exit 0
fi
if [ "$RUN" = assist ] || [ "$RUN" = paths ] || [ "$RUN" = ui ] || [ "$RUN" = actions ] || [ "$RUN" = scale ]; then exec /bin/sh /qa/assist.sh; fi
if [ "$RUN" = formats ]; then
    export IE_TEST_EXCHANGE=/tmp/results
    cd /opt/test
    timeout 90 ./Editor.Tests --roundtrip || exit 45
    timeout 120 ./Editor.Tests --preview-pixels || exit 51
    timeout 120 ./Editor.Tests --native-pixels || exit 53
    timeout 90 ./Editor.Tests --lifetime || exit 54
    timeout 120 ./Editor.Tests --render-profile || exit 52
    timeout 140 ./Editor.Tests --recovery-ui || exit 48
    timeout 40 python3 /qa/verify_orientations.py /tmp/results || exit 46
    kill -0 "$shellpid" || exit 47
    exit 0
fi
if [ "$RUN" = test ] || [ "$RUN" = all ]; then
    export IE_TEST_EXCHANGE=/tmp/results
    cd /opt/test
    mount | grep '/mnt/small ' || exit 30
    timeout 170 ./Editor.Tests --large || exit 31
    timeout 60 ./Editor.Tests --cross /opt/cross.imedproj || exit 38
    timeout 60 ./Editor.Tests --cross /tmp/results/cross.imedproj || exit 39
    timeout 160 ./Editor.Tests --ui || exit 32
    timeout 160 ./Editor.Tests --flow || exit 33
    timeout 160 ./Editor.Tests --access || exit 35
    timeout 40 python3 /qa/verify_images.py /tmp/results /opt/fixtures || exit 34
    echo "PROJECT-TRANSFER=$(base64 /tmp/results/cross.imedproj | tr -d '\n')"
fi
cd /opt/app
if [ "$RUN" = test ] || [ "$RUN" = all ]; then
    for scale in 1.5 2; do
        AVALONIA_SCREEN_SCALE_FACTORS="$scale" timeout 80 ./ImageEditor --smoke-test --software /opt/cross.imedproj > /tmp/dpi.log || { cat /tmp/dpi.log; exit 43; }
        cat /tmp/dpi.log
        grep -Fqx "Native display scale $scale" /tmp/dpi.log || exit 44
    done
fi
timeout 100 ./ImageEditor --smoke-test --software /opt/preview.imedproj || exit 41
timeout 100 ./ImageEditor --smoke-test /opt/cross.imedproj
code=$?
echo APP-EXIT=$code
test "$code" = 0 || exit "$code"
if [ "$SESSION" != xvfb ]; then kill -0 "$shellpid" || exit 1; fi
exit 0
