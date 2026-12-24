"""Exercise virtual GNOME monitors only in a disposable guest."""
from scenario import *
from gi.repository import Gio,GLib
bus=Gio.bus_get_sync(Gio.BusType.SESSION,None)
name='org.gnome.Mutter.DisplayConfig'
def request(call,args=None):
    return bus.call_sync(name,'/org/gnome/Mutter/DisplayConfig',name,call,args,None,
                         Gio.DBusCallFlags.NONE,12000,None).unpack()
def topology():
    serial,physical,logical,props=request('GetCurrentState')
    print('OUTPUTS',serial,[(p[0][0],[m[0] for m in p[1]][:6]) for p in physical],flush=True)
    print('LAYOUT',[(x,y,scale,transform,primary,[monitor[0] for monitor in monitors])
                    for x,y,scale,transform,primary,monitors,props in logical],flush=True)
    return serial,physical,logical
def geometry(win):
    geo={k:int(v) for k,v in (line.split('=',1) for line in x('getwindowgeometry','--shell',win).splitlines() if '=' in line) if k in ('X','Y','WIDTH','HEIGHT')}
    import re
    info=run('xwininfo','-id',win).decode()
    left,top=(int(re.search('Absolute upper-left '+axis+r':\s*(-?\d+)',info)[1]) for axis in ('X','Y'))
    print('WINDOW',geo,'absolute',left,top,run('xprop','-id',win,'_NET_FRAME_EXTENTS','_NET_WM_STATE').decode(),flush=True)
    return (left,top,geo['WIDTH'],geo['HEIGHT'])
def configure(serial,layout):
    request('ApplyMonitorsConfig',GLib.Variant('(uua(iiduba(ssa{sv}))a{sv})',(serial,1,layout,{})))
    time.sleep(2)
def mode(physical,n):
    return next((m for m in physical[n][1] if m[6].get('is-current')),physical[n][1][0])
def main():
    serial,physical,logical=topology()
    if len(logical)<2:raise RuntimeError('Need two connected displays')
    primary=next(n for n,p in enumerate(physical) if any(p[0][0]==l[5][0][0] and l[4] for l in logical))
    right=next(l for l in logical if not l[4])
    assert right[0]>0
    source='/opt/fixtures/edges.png'
    app=subprocess.Popen(['/opt/app/ImageEditor','--software',source])
    client=until(lambda:next((k for k,v in windows().items() if 'edges' in v and b'mutter-x11' not in run('xprop','-id',k,'WM_CLASS',check=False)),None),30,'import')
    focus(client)
    click('Adjust')
    slider=element('Brightness','slider')
    slider.queryValue().currentValue=37
    time.sleep(.45)
    x('windowsize',client,'870','590')
    x('windowmove',client,str(right[0]+40),str(right[1]+95))
    time.sleep(1)
    left,top,width,height=geometry(client)
    assert left+width//2>=right[0]
    x('windowminimize',client)
    time.sleep(.65)
    x('windowactivate',client)
    time.sleep(1)
    assert int(element('Brightness','slider').queryValue().currentValue)==37
    print('PASS adjust session survived resize and minimize',flush=True)
    key('ctrl+shift+e')
    modal=until(lambda:next((k for k,v in windows().items() if v and 'Image Editor' not in v and 'mutter' not in v and b'ImageEditor' in run('xprop','-id',k,'WM_CLASS',check=False)),None),12,'Apply/Discard dialog')
    left,top,width,height=geometry(modal)
    assert left+width//2>=right[0]
    serial,physical,logical=topology()
    keep=physical[primary][0][0]
    m=mode(physical,primary)
    configure(serial,[(0,0,1.0,0,True,[(keep,m[0],{})])])
    serial,physical,logical=topology()
    assert len(logical)==1
    print('WORKAREA',run('xprop','-root','_NET_WORKAREA').decode(),flush=True)
    positions=[geometry(win) for win in (client,modal)]
    for left,top,width,height in positions:
        assert 0<=left<m[1] and 0<=top<m[2] and left+width<=m[1]+2 and top+height<=m[2]+2
    assert x('getwindowfocus')==modal
    key('Escape')
    until(lambda:modal not in windows(),8,'dismiss modal while preserving the tool')
    assert int(element('Brightness','slider').queryValue().currentValue)==37
    click('Apply')
    key('ctrl+z')
    click('Adjust')
    assert int(element('Brightness','slider').queryValue().currentValue)==0
    click('Cancel')
    print('PASS live monitor removal with open dialog, restore, apply and undo',flush=True)
if __name__=='__main__':main()
