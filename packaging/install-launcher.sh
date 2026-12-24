#!/bin/sh
# Optional user-scoped integration. Never change mimeapps.list or a default application.
set -eu
case "$#" in
    0) remove=0;;
    1) [ "$1" = --remove ] || { echo "Usage: $0 [--remove]" >&2; exit 2; }; remove=1;;
    *) echo "Usage: $0 [--remove]" >&2; exit 2;;
esac
dir=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd -P)
case "${XDG_DATA_HOME:-}" in
    /*) data="$XDG_DATA_HOME";;
    *) data="$HOME/.local/share";;
esac
apps="$data/applications"
packages="$data/mime/packages"
file="$apps/local.image-editor.desktop"
mime="$packages/local.image-editor.xml"
mark='X-ImageEditor-Launcher=1'
mimemark='<!-- Image Editor launcher 1 -->'
owned() {
    path=$1
    if [ -L "$path" ] || { [ -e "$path" ] && { [ ! -f "$path" ] || ! grep -Fqx "$2" "$path"; }; }; then
        echo "A file managed by someone else is at $path. No changes made." >&2
        exit 1
    fi
}
owned "$file" "$mark"
owned "$mime" "$mimemark"
for tool in update-mime-database update-desktop-database desktop-file-validate; do
    command -v "$tool" >/dev/null || { echo "$tool is required. Install shared-mime-info and desktop-file-utils." >&2; exit 1; }
done
if [ "$remove" = 1 ]; then
    if [ -f "$file" ]; then rm -f -- "$file"; fi
    if [ -f "$mime" ]; then rm -f -- "$mime"; fi
else
    [ -x "$dir/ImageEditor" ] || { echo "Extract the complete archive before registering it." >&2; exit 1; }
    # Exec is a desktop-entry field, not a shell command. Keep whitespace and Unicode paths.
    case "$dir" in
        *'"'*|*'\'*|*'$'*|*'`'*) echo "Choose a folder without double quotes, backslashes, dollar signs or backticks." >&2; exit 1;;
    esac
    if printf '%s' "$dir" | LC_ALL=C grep -q '[[:cntrl:]]'; then
        echo 'Choose a folder without control characters.' >&2; exit 1
    fi
    escaped=$(printf '%s' "$dir" | sed 's/%/%%/g')
    mkdir -p "$apps" "$packages"
    stage=$(mktemp -d "$apps/.image-editor.XXXXXX")
    entry="$stage/local.image-editor.desktop"
    xml=$(mktemp "$packages/.image-editor.XXXXXX")
    trap 'rm -f -- "$entry" "$xml"; rmdir -- "$stage"' EXIT
    cat >"$entry" <<EOF
[Desktop Entry]
Type=Application
Name=Image Editor
Name[ar]=محرر الصور
Comment=Edit photos and screenshots locally
Exec="$escaped/ImageEditor" %F
Icon=$dir/ImageEditor.png
Terminal=false
Categories=Graphics;2DGraphics;RasterGraphics;
MimeType=image/png;image/jpeg;image/bmp;image/webp;application/x-imedproj;
$mark
EOF
    cat >"$xml" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
$mimemark
<mime-info xmlns="http://www.freedesktop.org/standards/shared-mime-info">
  <mime-type type="application/x-imedproj">
    <comment>Image Editor project</comment>
    <comment xml:lang="ar">مشروع محرر الصور</comment>
    <sub-class-of type="application/zip"/>
    <glob pattern="*.imedproj"/>
  </mime-type>
</mime-info>
EOF
    desktop-file-validate "$entry"
    chmod 644 "$entry" "$xml"
    mv -f -- "$xml" "$mime"
    mv -f -- "$entry" "$file"
fi
if [ -d "$data/mime" ]; then update-mime-database "$data/mime"; fi
if [ -d "$apps" ]; then update-desktop-database "$apps"; fi
if [ "$remove" = 1 ]; then echo "Removed the personal launcher and project type."
else echo "Registered Image Editor for this user. Run this script with --remove to undo."; fi
