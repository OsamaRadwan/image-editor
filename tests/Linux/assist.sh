#!/bin/sh
# No hardware audio output. Run Orca's real AT-SPI listener with a private profile and local speech log.
export IE_DISPOSABLE=yes GDK_BACKEND=x11 PYTHONUTF8=1
# Keep compositor failures distinct from editor failures in offline guest logs.
report_failure() {
    result=$?
    if [ "$result" -ne 0 ]; then
        echo "Desktop after failure: $SESSION"
        ls /tmp/.X11-unix
        tail -c 1200 /tmp/gnome.log
    fi
    exit "$result"
}
trap report_failure EXIT
export GTK_IM_MODULE=ibus XMODIFIERS=@im=ibus QT_IM_MODULE=ibus
export XDG_CONFIG_HOME="$HOME/.config" XDG_DATA_HOME="$HOME/.local/share" XDG_CACHE_HOME="$HOME/.cache" XDG_STATE_HOME="$HOME/.local/state"
mkdir -p "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME" "$XDG_STATE_HOME"
dbus-update-activation-environment DISPLAY XAUTHORITY XDG_SESSION_TYPE GDK_BACKEND 2>/tmp/env.log
dbus-send --session --type=method_call --print-reply --dest=org.a11y.Bus /org/a11y/bus org.freedesktop.DBus.Properties.Set string:org.a11y.Status string:IsEnabled variant:boolean:true 2>&1 | head -c 300
ibus-daemon -drx >/tmp/ibus.log 2>&1
dbus-send --session --type=method_call --print-reply --dest=org.a11y.Bus /org/a11y/bus org.freedesktop.DBus.Properties.Set string:org.a11y.Status string:ScreenReaderEnabled variant:boolean:true 2>&1 | head -c 300
echo INPUT
sleep 1
ibus engine
if [ "$RUN" = scale ]; then
    test "$SESSION" = xwayland || exit 67
    timeout 240 python3 /qa/scenario_scale.py
    code=$?
    echo SCALE-EXIT=$code
    tail -c 700 /tmp/app.log
    exit "$code"
fi
if [ "$RUN" = actions ]; then
    timeout 260 python3 /qa/scenario_actions.py
    code=$?
    echo ACTIONS-EXIT=$code
    tail -c 700 /tmp/app.log
    exit "$code"
fi
if [ "$RUN" = ui ]; then
    timeout 300 python3 /qa/scenario_io.py
    code=$?
    echo IO-EXIT=$code
    tail -c 700 /tmp/app.log
    tail -c 500 /tmp/ibus.log
    exit "$code"
fi
# Use the genuine speech dispatcher and eSpeak with an ALSA null device.
# Neither the VM nor the host needs a sound device. Avoid waiting on a nonexistent PipeWire daemon.
mkdir -p "$XDG_CONFIG_HOME/speech-dispatcher"
echo 'pcm.!default { type null }' > "$HOME/.asoundrc"
cat >"$XDG_CONFIG_HOME/speech-dispatcher/speechd.conf" <<'CONFIG'
LogLevel 3
AudioOutputMethod "alsa"
AudioALSADevice "null"
AddModule "espeak-ng" "sd_espeak-ng" "espeak-ng.conf"
DefaultModule espeak-ng
CONFIG
speech-dispatcher -d -t 0 >/tmp/dispatch.log 2>&1
sleep .5
timeout 5 spd-say -w "Editor reader check"
echo SPEECH-DISPATCHER=$?
tail -c 450 /tmp/dispatch.log
echo BUSES
dbus-send --session --type=method_call --print-reply --dest=org.a11y.Bus /org/a11y/bus org.a11y.Bus.GetAddress
python3 /qa/scenario_speech.py &
listener=$!
for i in $(seq 1 60); do
    if test -s /tmp/orca-tty; then break; fi
    kill -0 "$listener" || exit 52
    sleep .1
done
test -s /tmp/orca-tty || exit 52
terminal=$(cat /tmp/orca-tty)
case "$terminal" in /dev/pts/[0-9]*) ;; *) exit 52 ;; esac
orca --replace --disable=braille --debug-file="$terminal" >/tmp/orca.log 2>&1 &
orca=$!
sleep 3
if [ "$RUN" = paths ]; then
    timeout 300 python3 /qa/scenario_paths.py
else
    timeout 300 python3 /qa/scenario.py
fi
code=$?
echo ASSIST-EXIT=$code
tail -c 650 /tmp/app.log
tail -c 600 /tmp/ibus.log
kill -0 "$orca" || exit 50
tail -c 600 /tmp/orca.log
kill -0 "$listener" || exit 52
kill -INT "$orca"
sleep 1
kill "$listener"
grep -i 'SPEECH OUTPUT' /tmp/speech.log | cut -c1-110 | tail -n 110
test "$code" = 0 || exit "$code"
if [ "$RUN" = paths ]; then
    set -- 'Enter file paths directly' 'File path' 'Use path'
else
    set -- 'Adjust' 'Brightness slider 24' 'Apply' 'Shapes' 'Add centered shape' 'Rectangle' 'Compare original' 'Export image' 'Open image or project'
fi
for term in "$@"; do
    if grep -i 'SPEECH OUTPUT' /tmp/speech.log | grep -iq "$term"; then
        echo "PASS Orca announced $term"
    else
        echo "Missing announcement $term"
        error=51
    fi
done
exit "${error:-0}"
