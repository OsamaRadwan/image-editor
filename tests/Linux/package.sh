#!/bin/sh
# Unpack the download (not the publish tree) with no host disk, SDK, or network.
set -eu
test "$IE_DISPOSABLE" = yes
test "$(id -u)" = 1000
test -f /qa/flags
if command -v dotnet; then exit 21; fi
test ! -e /opt/app
export GDK_BACKEND=x11
export XDG_CONFIG_HOME="$HOME/.config" XDG_DATA_HOME="$HOME/.local/share" XDG_CACHE_HOME="$HOME/.cache" XDG_STATE_HOME="$HOME/.local/state"
folder="$HOME/Applications 1 صور"
mkdir -p "$folder" "$XDG_CONFIG_HOME/image-editor" "$XDG_DATA_HOME/image-editor/Drafts" "$XDG_DATA_HOME/applications"
cp /opt/preview.imedproj "$HOME/my work.imedproj"
cp /opt/fixtures/edges.png "$HOME/my export.png"
echo '"Dark"' >"$XDG_CONFIG_HOME/image-editor/appearance.json"
echo 'sample' >"$XDG_DATA_HOME/image-editor/Drafts/keep"
printf '[Default Applications]\nimage/png=prior.desktop\n' >"$XDG_CONFIG_HOME/mimeapps.list"
sha256sum "$HOME/my work.imedproj" "$HOME/my export.png" "$XDG_DATA_HOME/image-editor/Drafts/keep" "$XDG_CONFIG_HOME/image-editor/appearance.json" "$XDG_CONFIG_HOME/mimeapps.list" > /tmp/data.sum
cd "$folder"
tar -xzf /opt/release.tar.gz
cd ImageEditor
test -x ./ImageEditor
test -x ./install-launcher.sh
test -x ./ImageEditor.bin
# The executable entry script must preserve the caller's working directory,
# filenames and an allocator preference supplied by the desktop.
cp ./ImageEditor "$folder/check start"
cat >"$folder/check start.bin" <<'SH'
#!/bin/sh
set -eu
test "$PWD" = "$HOME"
test "$#" = 2
test "$1" = 'ملف # 25%.png'
test "$2" = '--software'
test "${MALLOC_MMAP_THRESHOLD_-unset}" = "$EXPECT_MAP"
SH
chmod +x "$folder/check start" "$folder/check start.bin"
ln -s "$folder/check start" "$HOME/launcher command"
(
    cd "$HOME"
    unset GLIBC_TUNABLES MALLOC_MMAP_THRESHOLD_
    EXPECT_MAP=262144 "./launcher command" 'ملف # 25%.png' --software
    MALLOC_MMAP_THRESHOLD_=524288 EXPECT_MAP=524288 "./launcher command" 'ملف # 25%.png' --software
    GLIBC_TUNABLES=glibc.malloc.mmap_threshold=524288 EXPECT_MAP=unset "./launcher command" 'ملف # 25%.png' --software
)
ln -s "$PWD/ImageEditor" "$HOME/editor link"
(cd "$HOME" && timeout 90 "./editor link" --smoke-test "my work.imedproj")
echo "PASS Linux entry point preserved relative paths, symlinks, arguments and allocator overrides"
python3 - <<'PY'
import hashlib,json
from pathlib import Path
report=json.loads(Path('build.json').read_text())
assert report['version']=='1.0.0' and report['selfContained']
for path,expected in report['sha256'].items():
    assert hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()==expected,path
print('PASS verified',len(report['sha256']),'published files')
PY
for library in ImageEditor.bin libSkiaSharp.so libHarfBuzzSharp.so libcoreclr.so; do
    /usr/lib64/ld-linux-x86-64.so.2 --list "./$library" >"/tmp/$library.deps"
    if grep 'not found' "/tmp/$library.deps"; then exit 15; fi
done
echo PASS native library resolution
timeout 90 ./ImageEditor --smoke-test /opt/cross.imedproj
timeout 90 ./ImageEditor --smoke-test --software /opt/preview.imedproj
desktop="$XDG_DATA_HOME/applications/local.image-editor.desktop"
mime="$XDG_DATA_HOME/mime/packages/local.image-editor.xml"
echo 'already here' >"$desktop"
if ./install-launcher.sh; then exit 27; fi
grep -q 'already here' "$desktop"
rm -f -- "$desktop"
./install-launcher.sh
./install-launcher.sh
desktop-file-validate "$desktop"
test -f "$mime"
grep -q "application/x-imedproj=local.image-editor.desktop;" "$XDG_DATA_HOME/applications/mimeinfo.cache"
grep -q 'application/x-imedproj:' "$XDG_DATA_HOME/mime/globs2"
python3 /qa/scenario_package.py
./install-launcher.sh --remove
./install-launcher.sh --remove
test ! -e "$desktop"
test ! -e "$mime"
test ! -e "$XDG_DATA_HOME/mime/globs2" || ! grep -q 'application/x-imedproj:' "$XDG_DATA_HOME/mime/globs2"
sha256sum -c /tmp/data.sum
echo PASS package offline launch, install, reinstall, project MIME, user data, default associations and removal
