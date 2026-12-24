"""Prepare an offline, throwaway Debian or Ubuntu test guest from hashed distribution packages."""
from pathlib import Path
import concurrent.futures, hashlib, json, lzma, os, re, subprocess, sys

ubuntu = sys.argv[1] == 'ubuntu'
assert ubuntu or sys.argv[1] == 'debian'
root = Path(os.environ['IE_TEST_EXCHANGE'])
if ubuntu: root /= 'ubuntu'
root.mkdir(exist_ok=True)
base = 'https://archive.ubuntu.com/ubuntu/' if ubuntu else 'https://deb.debian.org/debian/'
release = 'noble' if ubuntu else 'trixie'
def download(url, dest):
    subprocess.run(['curl.exe', '--proto', '=https', '-fsSL', '--max-time', '200', '--retry', '2', base+url, '-o', str(dest)],check=True)
def digest(file):
    with open(file,'rb') as stream: return hashlib.file_digest(stream,'sha256').hexdigest()

catalog = root/'packages.json'
if catalog.exists() and '--refresh' not in sys.argv:
    pkgs = json.loads(catalog.read_bytes())
else:
    pkgs = {}
    prefix = 'dists/'+release+'/'
    if not (root/'Release').exists() or '--refresh' in sys.argv: download(prefix+'Release',root/'Release')
    meta = (root/'Release').read_text()
    for part in (['main','universe'] if ubuntu else ['main']):
        page = part+'/binary-amd64/Packages.xz'
        filename = root/(page.replace('/','-') if ubuntu else 'Packages.xz')
        if not filename.exists() or digest(filename) not in meta: download(prefix+page,filename)
        if not re.search('^ '+digest(filename)+r'\s+\d+\s+'+re.escape(page)+'$',meta,re.M): raise ValueError(page)
        with lzma.open(filename,'rt',encoding='utf-8') as f:
            p = {}
            for line in f:
                if line == '\n':
                    if 'Package' in p: pkgs[p['Package']]=p
                    p={}
                elif line.startswith(('Package:', 'Version:', 'Depends:', 'Filename:', 'SHA256:', 'Size:', 'Provides:')):
                    k,v=line.split(': ',1)
                    p[k]=v.strip()
    catalog.write_text(json.dumps(pkgs))
alias={}
for pkg, fields in pkgs.items():
    for name in fields.get('Provides','').split(', '):
        if name: alias.setdefault(name.split()[0],pkg)
selected=set()
unknown=set()
# Only unpack runtime payloads. No postinst scripts, services, drivers, audio daemon or package manager.
skip = set('ubuntu-wallpapers ubuntu-wallpapers-noble cpp debconf debconf-2.0 perl perl-base adduser init-system-helpers init-system-helpers:any dpkg systemd systemd-sysv udev passwd keyboard-configuration apparmor xscreensaver-data tzdata python3-apt gnome-session-bin ubuntu-session gnome-control-center gdm3 gnome-settings-daemon gnome-session gnome-session-common power-profiles-daemon pipewire wireplumber evolution-data-server upower accountsservice gnome-backgrounds desktop-base gnome-themes-extra avahi-daemon gvfs gir1.2-accountsservice-1.0-data libpam-systemd dbus-user-session dbus-x11 systemd-timesyncd rtkit xdg-desktop-portal-gnome gnome-shell-extension-prefs'.split())
leaf = set('libc6 libgcc-s1 libstdc++6 busybox-static libssl3t64 fontconfig-config xkb-data xserver-common x11-xkb-utils libpam0g libpam-runtime libpam-modules x11-common python3-minimal linux-image-generic python3 gnome-shell-common gnome-desktop3-data libgl1-mesa-dri openssl shared-mime-info adwaita-icon-theme'.split())
def add(name, required=False):
    if not name or (name in skip and not required): return
    if name not in pkgs: name=alias.get(name,name)
    if name not in pkgs:
        unknown.add(name)
        return
    if name in selected: return
    selected.add(name)
    if name in leaf or name.startswith(('linux-image-','linux-modules-')): return
    for deps in pkgs[name].get('Depends','').split(','):
        names=[dep.strip().split(' ')[0].split(':')[0] for dep in deps.split('|')]
        if any(k in selected for k in names):continue
        add(next((k for k in names if k in pkgs),names[0]))
initial = """busybox-static libc6 libc-bin xauth libstdc++6 libgcc-s1 libssl3t64 libsystemd0 libfontconfig1 libfreetype6
libx11-6 libx11-xcb1 libxrandr2 libxi6 libice6 libsm6 libxrender1 libxext6 libxfixes3 libxcursor1
libxkbcommon0 libxkbcommon-x11-0 libxinerama1 libxkbfile1 libxcomposite1 xvfb xkb-data x11-xkb-utils libxfont2
libxau6 libglvnd0 libglx0 libgl1 libdrm2 libxdamage1 fonts-dejavu-core xdotool xclip x11-utils x11-xserver-utils
libglx-mesa0 libgl1-mesa-dri libegl-mesa0 libegl1 dbus-daemon dbus-bin dbus-session-bus-common at-spi2-core
libglib2.0-bin gsettings-desktop-schemas xwayland gnome-shell gnome-shell-common mutter libnotify-bin
shared-mime-info desktop-file-utils adwaita-icon-theme openssl fontconfig dbus-system-bus-common libc-l10n libglib2.0-dev-bin ibus ibus-gtk3 python3-cairo python3-gi-cairo python3-xlib python3-pil gnome-session-bin xdg-utils libjpeg-turbo-progs webp libpng-tools"""
if ubuntu: initial += ' libicu74 libdrm-amdgpu1 libdrm-intel1 libdrm-nouveau2 libdrm-radeon1 libsensors5 libllvm17t64 libglapi-mesa linux-image-6.8.0-31-generic'
else: initial += ' libicu76 libllvm19 mesa-libgallium'
if '--displays' in sys.argv:initial+=' xserver-xorg-video-dummy xserver-xorg-core'
if '--remote' in sys.argv:initial+=' tigervnc-standalone-server gir1.2-gtk-vnc-2.0'
if '--assist' in sys.argv:
    initial+=' orca python3-minimal python3 libatspi2.0-0 python3-pyatspi python3-gi python3-minimal speech-dispatcher-espeak-ng espeak-ng speech-dispatcher'
    initial+=' python3.12' if ubuntu else ' python3.13'
for n in initial.split()+[n for n in sys.argv[2:] if not n.startswith('-')]: add(n,True)
print(release, len(selected), sum(int(pkgs[k]['Size']) for k in selected)//1048576, 'MiB')
print('missing',sorted(unknown))
print('largest',[(k,int(pkgs[k]['Size'])//1048576) for k in sorted(selected,key=lambda n: -int(pkgs[n]['Size']))[:22]],flush=True)
plan={k:pkgs[k]['Version'] for k in sorted(selected)}
(root/'needed.json').write_text(json.dumps(plan,indent=1))
def fetch(n):
    f=root/(n+'.deb')
    sha=pkgs[n]['SHA256']
    try:
        if f.exists() and digest(f)==sha:return
        temp=f.with_suffix('.part')
        download(pkgs[n]['Filename'],temp)
        if digest(temp)!=sha: raise ValueError('checksum '+n)
        temp.replace(f)
    except Exception as ex: print('Failed',n,ex,flush=True); return n
if '--fetch' in sys.argv:
    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        failed=list(filter(None,pool.map(fetch,sorted(selected))))
    if failed: sys.exit('Incomplete '+str(failed))
    (root/'guest.json').write_text(json.dumps(plan,indent=1))
    print(release,'verified',len(selected))
