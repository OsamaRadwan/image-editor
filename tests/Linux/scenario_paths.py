"""Direct path entry and spoken controls. Only the disposable guest may run this."""
from scenario import *
from scenario_io import send_text, wait_document, wait_window


def path_field(value):
    def focused():
        for app in apps():
            if 'Image Editor' not in desc(app) and 'Avalonia' not in desc(app):
                continue
            for item in tree(app):
                if item.name == 'File path' and item.getState().contains(pyatspi.STATE_FOCUSED):
                    return item
        return None

    field = until(focused, 20, 'Focused File path')
    hear('File path')
    key('ctrl+a')
    send_text(value)
    text = field.queryText()
    until(lambda: text.getText(0, text.characterCount) == value, 8, 'Pasted literal path')
    button = element('Use path')
    button.queryComponent().grabFocus()
    hear('Use path')
    key('Return')
    print('PASS focused path field accepted an exact pasted value', flush=True)


def main():
    app, _ = launch()
    key('ctrl+comma')
    wait_window('Display settings')
    choice = element('Enter file paths directly', 'check box')
    choice.queryComponent().grabFocus()
    hear('Enter file paths directly')
    assert not choice.getState().contains(pyatspi.STATE_CHECKED)
    key('space')
    until(lambda: choice.getState().contains(pyatspi.STATE_CHECKED), 10, 'Enable path entry')
    click('Apply')
    until(lambda: 'Display settings' not in windows().values())
    source = Path.home() / 'صورة sample 01 #25%.png'
    original = Path('/opt/fixtures/edges.png').read_bytes()
    source.write_bytes(original)
    key('ctrl+o')
    wait_window('Open image or project')
    path_field('"' + str(source) + '"')
    wait_document('sample 01')
    click('Rotate right')
    key('ctrl+s')
    wait_window('Save project')
    project = Path.home() / 'نسخة 02.imedproj'
    path_field(str(project.with_suffix('')))
    until(lambda: project.is_file(), 20, 'Saved project')
    import zipfile
    with zipfile.ZipFile(project) as z:
        assert z.testzip() is None and 'manifest.json' in z.namelist()
    key('ctrl+shift+e')
    wait_window('Export image')
    click('Choose file')
    output = Path.home() / 'نتيجة 03.png'
    path_field(str(output))
    wait_window('Image exported')
    with Image.open(output) as encoded, Image.open(source) as src:
        assert encoded.size == (120, 192) and encoded.format == 'PNG'
        expected = src.convert('RGBA').transpose(Image.Transpose.ROTATE_270)
        assert ImageChops.difference(encoded.convert('RGBA').getchannel('A'), expected.getchannel('A')).getbbox() is None
    click('Done')
    assert source.read_bytes() == original
    key('ctrl+w')
    wait_window('Image Editor')
    key('ctrl+o')
    wait_window('Open image or project')
    path_field(str(project))
    wait_document('02')
    assert app.poll() is None
    print('PASS Orca path entry, bilingual filenames, rotated PNG, project reopen and original protection', flush=True)
    print('DONE-PATHS', flush=True)


if __name__ == '__main__':
    main()
