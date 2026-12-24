"""Open a completed export via the actual GNOME launcher. Test only the guest."""
from scenario_io import *
from gi.repository import Gio
import json

# The local handler records arguments and decodes the exported file. No program on
# the host is started and no associations are registered outside the guest.
def register_handlers():
    desktop = Path(os.environ["XDG_DATA_HOME"]) / 'applications'
    desktop.mkdir(exist_ok=True, parents=True)
    handler = desktop / 'editor-result-check.desktop'
    handler.write_text("""[Desktop Entry]
Name=Check exported file
Type=Application
Exec=/usr/bin/python3 /qa/scenario_result.py %u
Terminal=false
MimeType=image/png;inode/directory;
""")
    run('update-desktop-database', str(desktop))
    info = Gio.DesktopAppInfo.new_from_filename(str(handler))
    assert info
    for kind in ('image/png', 'inode/directory'):
        assert info.set_as_default_for_type(kind)
        assert Gio.AppInfo.get_default_for_type(kind, False).get_id() == handler.name
    print('PASS isolated file and folder handlers', flush=True)


def exported(target, button):
    key('ctrl+shift+e')
    wait_window('Export image')
    element('Choose file').queryComponent().grabFocus()
    time.sleep(.45)
    key('Return')
    time.sleep(1.15)
    filename(str(target), True)
    wait_window('Image exported')
    with Image.open(target) as image:
        image.load()
        assert image.size == (120, 192) and image.format == 'PNG'
    folder = button == 'Show in folder'
    receipt = Path('/tmp/checked-folder' if folder else '/tmp/checked-image')
    click(button)
    until(receipt.is_file, 18, button)
    data = json.loads(receipt.read_text())
    assert data['count'] == 1 and data['path'] == str(target.parent if folder else target), data
    print('PASS ' + button + ' received the exact Unicode path as one argument', flush=True)
    wait_document('edges')


def drafts():
    folder = Path(os.environ["XDG_DATA_HOME"]) / 'image-editor' / 'Drafts'
    return list(folder.glob('*/manifest.json'))


def main():
    register_handlers()
    app, win = launch()
    source = Path('/opt/fixtures/edges.png')
    before = source.read_bytes()
    run('/opt/app/ImageEditor', str(source), timeout=15)
    wait_document('edges')
    click('Rotate right')
    out = Path.home() / 'مجلد 1 #50%'
    out.mkdir()
    first = out / 'صورة 01 #25%.png'
    second = out / 'Another 02.png'
    exported(first, 'Open image')
    exported(second, 'Show in folder')
    exports = {f: f.read_bytes() for f in (first, second)}
    key('ctrl+w')
    wait_window('Save your project?')
    click('Keep recovery draft')
    wait_window('Image Editor')
    until(lambda: len(drafts()) == 1, 12, 'retained draft')
    name = 'Recovered 42 صورة'
    click('Rename draft')
    wait_window('Rename draft')
    box = element('Draft name', None)
    assert box.queryComponent().grabFocus()
    time.sleep(.45)
    key('ctrl+a')
    send_text(name)
    assert box.queryText().getText(0, -1) == name
    click('Rename')
    until(lambda: json.loads(drafts()[0].read_bytes())['name'] == name, 15, 'new stored name')
    click('Delete recovery draft')
    wait_window('Delete this draft?')
    click('Cancel')
    assert len(drafts()) == 1
    click(name)
    wait_document('Recovered 42')
    assert json.loads(drafts()[0].read_bytes())['recipe']['pose']['turns'] == 1
    print('PASS rename, canceled deletion and reopening a recovery draft with edits', flush=True)
    key('ctrl+w')
    wait_window('Save your project?')
    click('Keep recovery draft')
    wait_window('Image Editor')
    click('Delete recovery draft')
    wait_window('Delete this draft?')
    click('Delete draft')
    until(lambda: not drafts(), 14, 'confirmed removal')
    assert source.read_bytes() == before and all(f.read_bytes() == value for f, value in exports.items())
    assert app.poll() is None
    print('PASS confirmed draft deletion preserved both exports and the external original', flush=True)


if __name__ == '__main__':
    main()
