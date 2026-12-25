#!/bin/sh
# Run only in the diskless test VM. Never install anything on the host.
set -eu
[ "$(id -u)" = 0 ] && [ -f /qa/deb-sha ] && [ -f /qa/flags ] || exit 90
grep -q 'rdinit=/init' /proc/cmdline || exit 91
. /qa/flags
if [ "$1" = prepare ]; then
    echo "DEB-SHA256 $(cat /qa/deb-sha)"
    # Give the APT root its own /usr capacity. The outer desktop and
    # package mirror already use much of the default initramfs quota.
    mkdir -p /target/usr
    mount -t tmpfs -o size=1536m tmpfs /target/usr
    tar -xzf /qa/rootfs.tar.gz -C /target
    mount --bind /dev /target/dev
    mount --bind /dev/pts /target/dev/pts
    mount --bind /dev/shm /target/dev/shm
    mount -t proc proc /target/proc
    mount -t sysfs sys /target/sys
    mkdir -p /target/tmp/.X11-unix /target/qa /target/tmp/ie-ready
    chmod 1777 /target/tmp /target/tmp/.X11-unix
    cp /etc/machine-id /target/etc/machine-id
    cp /opt/fixtures/edges.png /target/qa/
    cp /qa/deb-sha /target/qa/
    cp /opt/preview.imedproj /target/qa/
    if [ -e /opt/cross.imedproj ]; then cp /opt/cross.imedproj /target/qa/; fi
    chroot /target /bin/sh -es -- "$RUN" "$SESSION" <<'INNER'
export DEBIAN_FRONTEND=noninteractive LC_ALL=C
. /etc/os-release
echo "TEST-OS $PRETTY_NAME"
echo "APT $(apt-get --version | head -1)"
echo "DPKG $(dpkg-deb --version | head -1)"
test "$(dpkg --print-architecture)" = amd64
test ! -e /usr/bin/image-editor
test ! -e /usr/share/dotnet
cd /tmp
file=image-editor_1.0.0_amd64.deb
echo "$(cat /qa/deb-sha)  $file" | sha256sum -c -
test "$(dpkg-deb -f "$file" Architecture)" = amd64
test "$(dpkg-deb -f "$file" Version)" = 1.0.0
test "$(dpkg-deb -f "$file" Package)" = image-editor
echo 'PASS native dpkg-deb control and archive inspection'
apt_local() {
    apt-get -o Dir::Etc::sourcelist=/offline.list -o Dir::Etc::sourceparts=- \
        -o Acquire::Languages=none -o APT::Get::List-Cleanup=0 "$@"
}
apt_local update >/tmp/indices.log || { tail -20 /tmp/indices.log; exit 31; }
# Test the smallest dependency set on X11 and normal APT defaults on XWayland.
case "$2" in
    x11) recommends=--no-install-recommends ;;
    xwayland) recommends=--install-recommends ;;
    *) exit 36 ;;
esac
if [ "$1" = deb-plan ]; then
    apt_local -s "$recommends" install "./$file" >plan.log || { tail -35 plan.log; exit 32; }
    sed -n 's/^Inst \([^ :]*\).*/DEPENDENCY \1/p' plan.log
    grep '^Inst image-editor ' plan.log
    echo 'PLAN COMPLETE'
    exit 0
fi
# The clean base contains apt and dpkg but no SDK, editor, or GUI libraries.
if ! getent passwd 1000 >/dev/null; then
    echo 'editor:x:1000:1000:Editor:/home/editor:/bin/sh' >>/etc/passwd
    echo 'editor:x:1000:' >>/etc/group
fi
home=$(getent passwd 1000 | cut -d: -f6)
case "$home" in /home/editor|/home/ubuntu) ;; *) exit 33 ;; esac
echo "$home" >/qa/home
mkdir -p "$home/.config/image-editor" "$home/.local/share/image-editor/Drafts" /run/user/1000
cp /qa/preview.imedproj "$home/my work صور.imedproj"
cp /qa/edges.png "$home/my export.png"
echo '"Dark"' >"$home/.config/image-editor/appearance.json"
echo 'keep' >"$home/.local/share/image-editor/Drafts/keep"
printf '[Default Applications]\nimage/png=prior.desktop\n' >"$home/.config/mimeapps.list"
chown -R 1000:1000 "$home" /run/user/1000
chmod 700 /run/user/1000
sha256sum "$home/my work صور.imedproj" "$home/my export.png" \
    "$home/.local/share/image-editor/Drafts/keep" "$home/.config/image-editor/appearance.json" \
    "$home/.config/mimeapps.list" >/qa/user.sha256
if [ ! -f /usr/sbin/policy-rc.d ]; then
    printf '#!/bin/sh\nexit 101\n' >/usr/sbin/policy-rc.d
    chmod 755 /usr/sbin/policy-rc.d
fi
id=io.github.OsamaRadwan.ImageEditor
verify_install() {
    apt_local check >/dev/null
    dpkg-query -s image-editor | grep '^Status: install ok installed$'
    dpkg --verify image-editor >/tmp/verify.log
    test ! -s /tmp/verify.log || { cat /tmp/verify.log; exit 39; }
    test -x /usr/bin/image-editor
    test "$(readlink -f /usr/bin/image-editor)" = /usr/lib/image-editor/ImageEditor
    test -x /usr/lib/image-editor/ImageEditor.bin
    test ! -e /usr/share/dotnet
    (cd /usr/lib/image-editor && sha256sum --quiet -c /qa/payload.sha256)
    echo "PASS $(wc -l </qa/payload.sha256) files match published linux-x64 archive"
    for lib in ImageEditor.bin libSkiaSharp.so libHarfBuzzSharp.so libcoreclr.so; do
        ldd "/usr/lib/image-editor/$lib" >"/tmp/$lib.deps"
        if grep 'not found' "/tmp/$lib.deps"; then exit 40; fi
    done
    test -s "/usr/share/icons/hicolor/256x256/apps/$id.png"
    test -s "/usr/share/mime/packages/$id.xml"
    test -s /usr/share/doc/image-editor/copyright
    desktop-file-validate "/usr/share/applications/$id.desktop"
    grep -F "application/x-imedproj=$id.desktop;" /usr/share/applications/mimeinfo.cache
    grep -F 'application/x-imedproj:*.imedproj' /usr/share/mime/globs2
    sha256sum -c --quiet /qa/user.sha256
    echo 'PASS native library resolution, desktop entry, icon, project association and user files'
}
# The minimal container roots skip documentation, unlike a desktop install.
# Include all files and make dpkg verify every checksum, including README.Debian.
for config in /etc/dpkg/dpkg.cfg.d/docker /etc/dpkg/dpkg.cfg.d/excludes; do
    if [ -e "$config" ] && grep -q '^path-exclude.*/usr/share/doc/' "$config"; then
        mv "$config" /qa/
    fi
done
echo 'Starting offline APT install'
apt_local -y "$recommends" install "./$file" >/tmp/install.log 2>&1 ||
    { tail -45 /tmp/install.log; exit 34; }
grep -E 'newly installed|Setting up image-editor' /tmp/install.log
verify_install
echo "PASS offline APT install $recommends"
apt_local -y "$recommends" --reinstall install "./$file" >/tmp/reinstall.log 2>&1 ||
    { tail -25 /tmp/reinstall.log; exit 35; }
grep -E 'reinstalled|Setting up image-editor' /tmp/reinstall.log
verify_install
if grep '^E:' /tmp/install.log /tmp/reinstall.log; then exit 37; fi
echo 'PASS same-version APT reinstall'
df -h / /usr
INNER
    exit $?
fi
[ "$1" = exercise ] && [ "$RUN" = deb ] || exit 94
# The desktop and input driver are outside the clean root. Share only the
# guest display sockets and a synchronization directory with the installed app.
mkdir -p /tmp/ie-ready
chown 1000:1000 /tmp/ie-ready
mount --bind /tmp/ie-ready /target/tmp/ie-ready
mount --bind /tmp/.X11-unix /target/tmp/.X11-unix
su editor -s /bin/sh -c 'cd /home/editor && exec dbus-run-session -- /bin/sh /qa/session.sh' &
driver=$!
count=0
while [ ! -f /tmp/ie-ready/screen ]; do
    kill -0 "$driver" && [ "$count" -lt 90 ] || exit 95
    sleep 1
    count=$((count + 1))
done
if [ "$SESSION" = xwayland ]; then
    export DISPLAY=:0 XAUTHORITY=/tmp/ie-ready/auth XDG_SESSION_TYPE=wayland
fi
HOME=$(cat /target/qa/home)
export HOME LANG=C.UTF-8 GDK_BACKEND=x11
chroot /target /usr/bin/setpriv --reuid=1000 --regid=1000 --clear-groups \
    /usr/bin/dbus-run-session -- /bin/sh -es <<'USER'
test "$(id -u)" = 1000
cd "$HOME"
echo "Testing installed launcher as $(id -un) with $XDG_SESSION_TYPE"
test "$(command -v image-editor)" = /usr/bin/image-editor
project="my work صور.imedproj"
id=io.github.OsamaRadwan.ImageEditor
gio info -a standard::content-type "$project" | grep -F 'standard::content-type: application/x-imedproj'
gio mime application/x-imedproj | grep -F "$id.desktop"
echo 'PASS GIO recognizes the project and application'
timeout 90 image-editor --smoke-test "$project"
if [ -s /qa/cross.imedproj ]; then project2=/qa/cross.imedproj; else project2=$project; fi
timeout 90 image-editor --smoke-test --software "$project2"
echo 'PASS normal and software rendering through the installed command'
gio launch "/usr/share/applications/$id.desktop" "$HOME/$project"
touch /tmp/ie-ready/launch
count=0
while [ ! -f /tmp/ie-ready/done ]; do
    [ "$count" -lt 90 ] && [ ! -f /tmp/ie-ready/failed ] || exit 96
    sleep 1
    count=$((count + 1))
done
USER
wait "$driver"
chroot /target /bin/sh -es <<'REMOVE'
export DEBIAN_FRONTEND=noninteractive LC_ALL=C
id=io.github.OsamaRadwan.ImageEditor
sha256sum --quiet -c /qa/user.sha256
apt-get -o Dir::Etc::sourcelist=/offline.list -o Dir::Etc::sourceparts=- \
    -y purge image-editor >/tmp/remove.log 2>&1 || { tail -20 /tmp/remove.log; exit 41; }
grep -F 'Removing image-editor' /tmp/remove.log
test ! -e /usr/lib/image-editor
test ! -e /usr/bin/image-editor && test ! -L /usr/bin/image-editor
test ! -e /usr/share/doc/image-editor
test ! -e "/usr/share/applications/$id.desktop"
test ! -e "/usr/share/mime/packages/$id.xml"
test ! -e "/usr/share/icons/hicolor/256x256/apps/$id.png"
if grep -F "$id.desktop" /usr/share/applications/mimeinfo.cache; then exit 42; fi
if grep -F 'application/x-imedproj:' /usr/share/mime/globs2; then exit 43; fi
if dpkg-query -s image-editor 2>/dev/null; then exit 44; fi
sha256sum -c /qa/user.sha256
echo 'PASS APT purge removed package and associations, preserving projects, exports, settings, drafts and defaults'
REMOVE
