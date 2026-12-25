#!/usr/bin/busybox sh
export PATH=/usr/bin:/usr/sbin:/bin:/sbin HOME=/root LANG=C.UTF-8
/usr/bin/busybox --install -s /usr/bin
mount -t devtmpfs devtmpfs /dev
mount -t proc proc /proc
mount -t sysfs sys /sys
mkdir -p /dev/shm /dev/pts /var/lib/dbus /run/dbus /var/cache/fontconfig /var/lib/AccountsService
mount -t tmpfs -o mode=1777,size=512m tmpfs /dev/shm
mount -t devpts devpts /dev/pts
exec >/dev/console 2>&1
. /qa/flags
echo START-IMAGE-EDITOR-CHECK "$RUN" "$SESSION"
if [ -e /qa/release ]; then echo "RELEASE-SHA256 $(cat /qa/release)"; fi
hostname editor-test
if [ "$RUN" = deb-plan ] || [ "$RUN" = deb ]; then
    /bin/sh /qa/deb_lifecycle.sh prepare
    code=$?
    if [ "$RUN" = deb-plan ] || [ "$code" != 0 ]; then
        echo GUEST-EXIT=$code
        poweroff -f
        exit "$code"
    fi
fi
cat /etc/os-release
uname -a
free -m
date
mkdir -p /tmp/.X11-unix /run/user/1000 /home/editor /mnt/small /mnt/removable /tmp/results
chmod 1777 /tmp/.X11-unix
chmod 700 /run/user/1000
mount -t tmpfs -o size=1024k tmpfs /mnt/small
mkdir -p /mnt/backing
chmod 555 /mnt/removable
mount -t tmpfs -o size=8192k tmpfs /mnt/backing
mount --bind /mnt/backing /mnt/removable
chown -R 1000:1000 /home/editor /run/user/1000 /mnt/small /mnt/backing /tmp/results
if [ "$RUN" = test ] || [ "$RUN" = all ]; then
    export IE_REMOVABLE_TEST=disposable
    (
        while [ ! -e /tmp/results/removal-request ]; do sleep .2; done
        umount /mnt/removable && touch /run/editor-test-removed
    ) &
fi
ln -sf /etc/machine-id /var/lib/dbus/machine-id
glib-compile-schemas /usr/share/glib-2.0/schemas 2>&1 | head -c 800
if [ ! -e /usr/share/mime/mime.cache ]; then update-mime-database /usr/share/mime >/tmp/mime.log 2>&1; fi
dbus-daemon --system --fork
export DOTNET_EnableDiagnostics=0 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0 DOTNET_PROCESSOR_COUNT=4
export XDG_RUNTIME_DIR=/run/user/1000 XDG_DATA_DIRS=/usr/local/share:/usr/share XDG_CURRENT_DESKTOP=GNOME
export DISPLAY=:7 XDG_SESSION_TYPE=x11 GSETTINGS_BACKEND=memory GDK_BACKEND=x11
export LIBGL_ALWAYS_SOFTWARE=1 GALLIUM_DRIVER=llvmpipe LP_NUM_THREADS=2
if [ "$RUN" = displays ] && [ "$SESSION" = x11 ]; then
    # The Xorg dummy driver exposes real RandR outputs in a diskless disposable guest.
    cat >/tmp/monitors.conf <<'CONF'
Section "ServerFlags"
    Option "AutoAddDevices" "off"
    Option "AutoEnableDevices" "off"
    Option "AutoAddGPU" "off"
    Option "AllowMouseOpenFail" "on"
EndSection
Section "Device"
    Identifier "card"
    Driver "dummy"
    VideoRam 32768
EndSection
Section "Monitor"
    Identifier "monitor"
    HorizSync 20-120
    VertRefresh 59.5-60.5
EndSection
Section "Screen"
    Identifier "screen"
    Device "card"
    Monitor "monitor"
    DefaultDepth 24
    SubSection "Display"
        Depth 24
        Virtual 2560 1024
        Modes "1024x768" "800x600"
    EndSubSection
EndSection
CONF
    /usr/lib/xorg/Xorg :7 -ac -noreset -nolisten tcp -novtswitch -sharevts -config /tmp/monitors.conf -logfile /tmp/xorg.log >/tmp/x.log 2>&1 &
    sleep 1
    tail -c 450 /tmp/xorg.log
fi
# Run the desktop and editor as an unprivileged user, without SDK, network, global installations or host files.
if [ "$RUN" = deb ]; then
    /bin/sh /qa/deb_lifecycle.sh exercise
else
    su editor -s /bin/sh -c 'cd /home/editor && exec dbus-run-session -- /bin/sh /qa/session.sh'
fi
echo GUEST-EXIT=$?
free -m
poweroff -f
