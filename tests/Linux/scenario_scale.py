"""Move a real XWayland editor between differently scaled virtual monitors."""
from scenario_io import *
from scenario_displays import configure, geometry, topology
import json
import re
import zipfile


def modes():
    serial, outputs, logical = topology()
    assert len(outputs) == 2
    for device, settings, *_ in outputs:
        print('SCALES', device[0], [(m[0], m[5]) for m in settings], flush=True)
    for chosen in (1, 0):
        target = outputs[chosen]
        candidates = [m for m in target[1] if all(s in m[5] for s in (1., 1.5, 2.))]
        if candidates:
            fixed = outputs[1-chosen]
            other = next((m for m in fixed[1] if m[1:3] == (1024, 768)), fixed[1][0])
            return (fixed[0][0], other), (target[0][0], max(candidates, key=lambda m:m[1]))
    raise AssertionError('No virtual output offers all three monitor scales')


def layout(panels, factor):
    (fixed, left), (output, right) = panels
    serial, _, _ = topology()
    configure(serial, [(0, 0, 1., 0, True, [(fixed, left[0], {})]),
                       (left[1], 0, factor, 0, False, [(output, right[0], {})])])
    _, _, monitors = topology()
    assert len(monitors) == 2
    assert any(m[2] == factor and not m[4] and m[5][0][0] == output for m in monitors)
    assert any(m[2] == 1 and m[4] for m in monitors)
    xrandr = run('xrandr','--listactivemonitors').decode()
    print('SCALED X11 GEOMETRY',xrandr,flush=True)
    bounds = [(int(x),int(y),int(w),int(h)) for w,h,x,y in
              re.findall(r'(\d+)/\d+x(\d+)/\d+\+(\d+)\+(\d+)', xrandr)]
    assert len(bounds) == 2, bounds
    return sorted(bounds)


def move_to(win, bounds):
    x0,y0,w,h = bounds
    x('windowsize',win,str(min(w-20,920)),str(min(h-65,650)))
    x('windowmove',win,str(x0+10),str(y0+48))
    time.sleep(1.25)
    a,b,width,height = geometry(win)
    assert x0 <= a+width//2 < x0+w and y0 <= b+height//2 < y0+h


def project(name):
    key('ctrl+shift+s')
    wait_window('Save project')
    path = Path.home() / (name+'.imedproj')
    filename(str(path),True)
    until(path.exists,16,'Save project')
    wait_document(name)
    with zipfile.ZipFile(path) as f:
        return json.loads(f.read('manifest.json'))['recipe']


def export(name):
    export_image((800,600), name)
    with Image.open(Path.home()/name) as f:
        return f.convert('RGBA').tobytes()


def main():
    panels = modes()
    screens = layout(panels,1.)
    app, win = launch()
    original = Path('/opt/fixtures/preview-v0.1.imedproj')
    source = Path.home()/'Scale test.imedproj'
    shutil.copyfile(original,source)
    run('/opt/app/ImageEditor',str(source),timeout=15)
    wait_document('Scale test')
    move_to(win,screens[0])
    draw_across_edge(win)
    first = project('Before')
    kinds = [m['kind'].lower() for m in first['marks']]
    assert kinds.count('text') == 1 and kinds.count('pen') == 2 and 'rectangle' in kinds, kinds
    pixels = export('Before.png')
    key('ctrl+1')
    click('Adjust')
    element('Brightness','slider').queryValue().currentValue=37
    time.sleep(.7)
    for scale in (1.5,2.,1.):
        left,right = layout(panels,scale)
        for bounds in (right,left):
            move_to(win,bounds)
            assert int(element('Brightness','slider').queryValue().currentValue) == 37
        print(f'PASS active edit across GNOME monitors at {int(scale*100)} percent',flush=True)
    click('Cancel')
    click('Compare original')
    click('Return to edited image')
    last = project('After')
    assert last == first, 'Monitor changes modified drawing or text coordinates'
    assert pixels == export('After.png'), 'Image pixels changed after moving displays'
    assert source.read_bytes() == original.read_bytes() and app.poll() is None
    print('PASS unchanged project recipe and all 480000 exported pixels after mixed monitor scales',flush=True)


if __name__=='__main__':
    main()
