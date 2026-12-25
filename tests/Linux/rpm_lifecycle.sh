#!/bin/bash
# Only use in a new, disposable x86_64 RPM test system.
set -euo pipefail
export LC_ALL=C.UTF-8
cd /var/tmp/ie-check
[[ $1 && $(uname -m) == x86_64 && -f allow-disposable-rpm-test ]] || exit 90
grep -qx 'Image Editor disposable package tests' allow-disposable-rpm-test || exit 91
source /etc/os-release
pkg=image-editor-1.0.0-1.x86_64.rpm
app=io.github.OsamaRadwan.ImageEditor
desktop=/usr/share/applications/$app.desktop
icon=/usr/share/icons/hicolor/256x256/apps/$app.png
mime=/usr/share/mime/packages/$app.xml
home=/home/iecheck
lib=/usr/lib64/image-editor
if [[ $1 == user ]]; then
    [[ $(id -un) == iecheck && $DISPLAY == :93 && -f /tmp/ie-offline-test ]] || exit 94
    # Check the actual network namespace rather than the host's sysfs view.
    awk -F: 'NR > 2 && $1 !~ /^ *lo$/ {exit 1}' /proc/net/dev
    echo "PASS offline desktop, uid=$(id -u), session=$XDG_SESSION_TYPE"
    if [[ $XDG_SESSION_TYPE == wayland ]]; then
        export WAYLAND_DISPLAY=wayland-editor
        weston --no-config --backend=headless --renderer=pixman --width=1440 --height=900 \
            --idle-time=0 --socket="$WAYLAND_DISPLAY" >/tmp/weston.log 2>&1 &
        for i in {1..100}; do
            if [[ -S $XDG_RUNTIME_DIR/$WAYLAND_DISPLAY ]]; then break; fi
            sleep .1
        done
        test -S "$XDG_RUNTIME_DIR/$WAYLAND_DISPLAY" || { tail /tmp/weston.log; exit 95; }
        Xwayland "$DISPLAY" -geometry 1440x900 -shm -nolisten tcp -noreset >/tmp/display.log 2>&1 &
    else
        Xvfb "$DISPLAY" -screen 0 1440x900x24 -nolisten tcp -noreset >/tmp/display.log 2>&1 &
    fi
    displaypid=$!
    for i in {1..100}; do
        if [[ -S /tmp/.X11-unix/X93 ]]; then break; fi
        sleep .1
    done
    test -S /tmp/.X11-unix/X93 && kill -0 "$displaypid" || { cat /tmp/display.log; exit 96; }
    cd "$HOME"
    test "$(readlink -f "$(command -v image-editor)")" = "$lib/ImageEditor"
    project="my work صور.imedproj"
    gio info -a standard::content-type "$project" | grep -F 'standard::content-type: application/x-imedproj'
    gio mime application/x-imedproj | grep -F "$app.desktop"
    timeout 90 image-editor --smoke-test "$project"
    timeout 90 image-editor --smoke-test --software /var/tmp/ie-check/cross.imedproj
    echo 'PASS installed command with normal and software graphics'
    timeout 120 python3 -B /var/tmp/ie-check/package_desktop.py
    exit 0
fi
[[ $EUID == 0 ]] || exit 90

# Include the RPM's README even on minimal container images configured with nodocs.
args=(-y --setopt=tsflags= --setopt=timeout=40 --setopt=retries=3 --setopt=max_parallel_downloads=6)
case "$ID" in
    almalinux) args+=(--setopt=install_weak_deps=False --disablerepo='*' --enablerepo='baseos,appstream'
        --setopt=baseos.mirrorlist= --setopt=appstream.mirrorlist=
        --setopt=baseos.baseurl='https://repo.almalinux.org/almalinux/$releasever/BaseOS/$basearch/os/'
        --setopt=appstream.baseurl='https://repo.almalinux.org/almalinux/$releasever/AppStream/$basearch/os/') ;;
    fedora) args+=(--repo=fedora --repo=updates) ;;
    *) echo "Use a disposable Fedora or AlmaLinux system"; exit 92 ;;
esac

transaction() {
    local label=$1
    shift
    if ! dnf "${args[@]}" "$@" >"dnf-$label.log" 2>&1; then
        tail -25 "dnf-$label.log"
        return 1
    fi
    echo "PASS DNF $label"
}
verify() {
    rpm -q --qf '%{NAME}-%{VERSION}-%{RELEASE}.%{ARCH}\n' image-editor | grep -Fx image-editor-1.0.0-1.x86_64
    rpm --verify image-editor
    test -x /usr/bin/image-editor
    test "$(readlink -f /usr/bin/image-editor)" = "$lib/ImageEditor"
    test -x "$lib/ImageEditor.bin"
    test ! -e /usr/share/dotnet
    (cd "$lib" && sha256sum --quiet -c /var/tmp/ie-check/payload.sha256)
    echo "PASS $(wc -l <payload.sha256) application files match Linux archive"
    for binary in ImageEditor.bin libSkiaSharp.so libHarfBuzzSharp.so libcoreclr.so; do
        /lib64/ld-linux-x86-64.so.2 --list "$lib/$binary" >"$binary.libs"
        if grep -F 'not found' "$binary.libs"; then return 1; fi
    done
    desktop-file-validate "$desktop"
    test -s "$icon"
    test -s "$mime"
    test -s /usr/share/doc/image-editor/README.rpm
    grep -F "application/x-imedproj=$app.desktop;" /usr/share/applications/mimeinfo.cache
    grep -F 'application/x-imedproj:*.imedproj' /usr/share/mime/globs2
    sha256sum --quiet -c user.sha256
    echo "PASS RPM verification, native libraries, shortcut, icon, project MIME and user data"
}

case "$1" in
    prepare)
        echo "OS $PRETTY_NAME"
        rpm --version
        dnf --version | sed -n '1p'
        sha256sum -c SHA256SUMS.txt
        rpm --checksig --nosignature "$pkg"
        test ! -e /usr/bin/image-editor
        test ! -e /usr/share/dotnet
        if rpm -q image-editor >/dev/null || id iecheck >/dev/null 2>&1 || test -e "$home"; then exit 93; fi
        useradd --create-home --user-group --shell /bin/bash iecheck
        mkdir -p "$home/.config/image-editor" "$home/.local/share/image-editor/Drafts"
        cp preview.imedproj "$home/my work صور.imedproj"
        cp edges.png "$home/export.png"
        echo '"Dark"' >"$home/.config/image-editor/appearance.json"
        echo 'draft' >"$home/.local/share/image-editor/Drafts/keep"
        printf '[Default Applications]\nimage/png=prior.desktop\n' >"$home/.config/mimeapps.list"
        chown -R iecheck:iecheck "$home"
        sha256sum "$home/my work صور.imedproj" "$home/export.png" "$home/.config/mimeapps.list" \
            "$home/.local/share/image-editor/Drafts/keep" "$home/.config/image-editor/appearance.json" >user.sha256
        echo 'PASS clean system and synthetic user files'
        ;;
    install|reinstall)
        test -s user.sha256
        sha256sum -c SHA256SUMS.txt
        transaction "$1" "$1" "./$pkg"
        verify
        ;;
    x11|wayland)
        verify
        # No host desktop, global session bus, network, clipboard or user accounts.
        unshare --mount --net --fork --pid --kill-child --propagation private /bin/bash -ec '
            mount -t tmpfs -o mode=1777,size=512m tmpfs /tmp
            mkdir -m 1777 /tmp/.X11-unix
            install -d -o iecheck -g iecheck -m 0700 /tmp/xdg-editor
            touch /tmp/ie-offline-test
            exec runuser -u iecheck -- env -i PATH=/usr/local/bin:/usr/bin:/bin HOME=/home/iecheck \
                USER=iecheck LOGNAME=iecheck LANG=C.UTF-8 XDG_RUNTIME_DIR=/tmp/xdg-editor \
                DISPLAY=:93 GDK_BACKEND=x11 XDG_SESSION_TYPE="$1" GSETTINGS_BACKEND=memory \
                DOTNET_EnableDiagnostics=0 DOTNET_PROCESSOR_COUNT=4 LP_NUM_THREADS=2 \
                dbus-run-session -- /bin/bash /var/tmp/ie-check/rpm_lifecycle.sh user
        ' test-desktop "$1"
        sha256sum --quiet -c user.sha256
        ;;
    remove)
        test -s user.sha256
        rpm -q image-editor
        transaction remove remove image-editor
        if rpm -q image-editor >/dev/null; then exit 40; fi
        test ! -e /usr/bin/image-editor
        test ! -L /usr/bin/image-editor
        for file in "$lib" "$icon" "$mime" "$desktop" /usr/share/doc/image-editor; do
            test ! -e "$file"
        done
        if [[ -e /usr/share/applications/mimeinfo.cache ]] &&
            grep -F "$app.desktop" /usr/share/applications/mimeinfo.cache; then exit 41; fi
        if [[ -e /usr/share/mime/globs2 ]] && grep -F 'application/x-imedproj:' /usr/share/mime/globs2; then exit 42; fi
        sha256sum -c user.sha256
        echo 'PASS removal cleaned up files and associations and preserved project, export, draft, settings and defaults'
        ;;
    verify) verify ;;
    tools)
        transaction tools --setopt=install_weak_deps=False install xorg-x11-server-Xvfb util-linux libXtst python3
        command -v runuser
        command -v Xvfb
        ;;
    wayland-tools)
        transaction wayland-tools --setopt=install_weak_deps=False install weston xorg-x11-server-Xwayland
        command -v weston
        command -v Xwayland
        ;;
    *) exit 94 ;;
esac
