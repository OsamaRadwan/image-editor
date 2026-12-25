"""Build an initramfs and run the exact unpacked editor offline in a disposable OS.
See docs/Validation.md. The guest has no disks, shares, or network device.
"""
import base64, re, argparse, gzip, hashlib, io, json, os, shutil, subprocess, sys, tarfile, time
from pathlib import Path
build=Path(os.environ['IE_BUILD'])
sys.path.insert(0,str(build/'py'))
import zstandard
files=Path(__file__).resolve().parent
p=argparse.ArgumentParser()
p.add_argument('os',choices=['debian','ubuntu'])
p.add_argument('--base',action='store_true')
p.add_argument('--memory',type=int,choices=[4096,8192],default=4096)
p.add_argument('--session',choices=['x11','xwayland','xvfb','remote'],default='x11')
p.add_argument('--run',choices=['prepare','diagnose','readiness','test','profile','launch','benchmark','bench48','extended','sustained','allocator','all','ui','assist','paths','package','deb-plan','deb','displays','formats','actions','scale'],default='diagnose')
p.add_argument('--software',action='store_true')
p.add_argument('--release',action='store_true',help='Read the actual release archive instead of the development publish folder.')
p.add_argument('--tcg',action='store_true')
p.add_argument('--seconds',type=int,default=420)
p.add_argument('--extra',default='')
p.add_argument('--mmap-kib',type=int,choices=(128,256),help='Override only the disposable guest allocator for a comparison.')
p.add_argument('--distribution',type=Path,default=files.parents[1]/'dist')
args=p.parse_args()
if args.run in ('deb-plan','deb') and args.session not in ('x11','xwayland'):
    p.error('The Debian installer tests require --session x11 or xwayland')
if args.run=='readiness' and (args.session!='xwayland' or not args.release):
    p.error('The delayed display test requires --session xwayland --release')
# A release can use an existing kernel and QEMU installation without
# sharing project samples, logs or the in-progress initramfs with other runs.
exchange=Path(os.environ['IE_TEST_EXCHANGE'])
cache=Path(os.environ.get('IE_GUEST_CACHE',exchange))
root=cache/'ubuntu' if args.os=='ubuntu' else cache
paths=set()
count=0
def add(name,mode=0o100644,data=b''):
    global count
    name=name.strip('/')
    if not name or name in paths or '..' in name.split('/'):return
    if '/' in name:add(name.rsplit('/',1)[0],0o40755)
    paths.add(name)
    count+=1
    encoded=name.encode()+b'\0'
    row=b'070701'+b''.join(b'%08x'%x for x in (count,mode,0,0,1,1789000000,len(data),0,0,0,0,len(encoded),0))+encoded
    output.write(row+b'\0'*(-len(row)%4))
    output.write(data+b'\0'*(-len(data)%4))
def unpack(archive):
    for item in archive:
        name=item.name.removeprefix('./').rstrip('/')
        if not name or name.startswith(('usr/share/doc/','usr/share/man/','usr/share/locale/','usr/share/lintian/','usr/lib/debug/','usr/share/info/','usr/share/bug/','var/','etc/init.d/','usr/share/help/','usr/share/gtk-doc/','usr/share/backgrounds/','usr/share/gir-1.0/')):continue
        if name.startswith('boot/vmlinuz-'):
            (root/'linux').write_bytes(archive.extractfile(item).read())
            continue
        for d in ['bin','sbin','lib','lib64']:
            if name.startswith(d+'/'): name='usr/'+name
        if item.issym():add(name,0o120777,item.linkname.encode())
        elif item.islnk():add(name,0o120777,('/'+item.linkname.removeprefix('./')).encode())
        elif item.isfile():add(name,0o100000|(item.mode&0o777),archive.extractfile(item).read())
        elif item.isdir():add(name,0o40000|(item.mode&0o777))
def unpack_deb(n):
    with (root/(n+'.deb')).open('rb') as f:
        assert f.read(8)==b'!<arch>\n'
        while section:=f.read(60):
            label=section[:16].strip().strip(b'/')
            size=int(section[48:58])
            if label.startswith(b'data.tar.'):
                data=io.BytesIO(f.read(size))
                if label.endswith(b'.zst'):data=zstandard.ZstdDecompressor().stream_reader(data)
                with tarfile.open(fileobj=data,mode='r|*') as archive:unpack(archive)
                return
            f.seek(size+size%2,1)
    raise ValueError(n)
base=root/'base.cpio.gz'
if args.base or not base.exists():
    plan=json.loads((root/'guest.json').read_bytes())
    packages=json.loads((root/'packages.json').read_bytes())
    with gzip.open(base.with_suffix('.building'),'wb',compresslevel=1) as output:
        for n in ('sbin','bin','lib','lib64'):add(n,0o120777,b'usr/'+n.encode())
        for n in ('dev','proc','sys','run','root','var/log','var/cache','usr/sbin','usr/lib64','opt','home','etc/fonts/conf.d','run/dbus'): add(n,0o40755)
        add('tmp',0o41777)
        add('etc/passwd',data=b'root:x:0:0:root:/root:/bin/sh\nmessagebus:x:101:101::/nonexistent:/bin/false\neditor:x:1000:1000:Editor:/home/editor:/bin/sh\n')
        add('etc/group',data=b'root:x:0:\nmessagebus:x:101:\neditor:x:1000:\n')
        info='NAME='+args.os+'\nVERSION_ID='+('24.04' if args.os=='ubuntu' else '13')+'\nID='+args.os+'\n'
        add('etc/os-release',data=info.encode())
        add('etc/hosts',data=b'127.0.0.1 localhost editor-test\n')
        add('etc/machine-id',data=b'7839f197995948c591183a3de67546e9\n')
        add('etc/localtime',0o120777,b'/usr/share/zoneinfo/UTC')
        for n in plan:
            with (root/(n+'.deb')).open('rb') as f:assert hashlib.file_digest(f,'sha256').hexdigest()==packages[n]['SHA256'],n
            unpack_deb(n)
        assert 'usr/bin/busybox' in paths
        add('usr/lib64/ld-linux-x86-64.so.2',0o120777,b'/usr/lib/x86_64-linux-gnu/ld-linux-x86-64.so.2')
        add('usr/bin/python3',0o120777,b'python3.12' if args.os=='ubuntu' else b'python3.13')
        add('TRAILER!!!',0)
    base.with_suffix('.building').replace(base)
    print('Built',args.os,len(paths),base.stat().st_size//1048576,'MiB',flush=True)
    paths.clear()
if args.run=='prepare':sys.exit(0)
def tree(folder,prefix,launcher=None):
    if not folder.is_dir():return
    for file in sorted(folder.rglob('*')):
        if file.is_file() and file.suffix!='.pdb':
            executable=file.name in ('ImageEditor','Editor.Tests') or file.suffix in ('.so','.sh')
            name=prefix+'/'+file.relative_to(folder).as_posix()
            if launcher is not None and name=='opt/test/Editor.Tests':
                # Run the measurement host with the exact same entry script as
                # the shipped program. Its ELF stays alongside the test DLL.
                add(name,0o100755,launcher)
                name+='.bin'
            add(name,0o100755 if executable else 0o100644,file.read_bytes())
test_launcher=None
image=exchange/'live.cpio.gz'
# Concatenated compressed cpio members are processed in order by the kernel.
shutil.copyfile(base,image)
with gzip.open(image,'ab',compresslevel=1) as output:
    if args.run in ('deb-plan','deb'):
        from deb_guest import append_files
        append_files(add, build, root, args.os, args.distribution, args.run, args.session)
    elif args.run=='package' or args.release:
        filename='ImageEditor-1.0.0-linux-x64.tar.gz'
        data=(args.distribution/filename).read_bytes()
        digest=hashlib.sha256(data).hexdigest()
        if digest+'  '+filename not in (args.distribution/'SHA256SUMS.txt').read_text().splitlines():
            raise ValueError('Unexpected release archive digest')
        if args.run=='package':
            add('opt/release.tar.gz',data=data)
        else:
            with tarfile.open(fileobj=io.BytesIO(data),mode='r:gz') as archive:
                if args.run in ('profile','launch','benchmark','bench48','extended','sustained','allocator','test','all','formats'):
                    expected=json.loads(archive.extractfile('ImageEditor/build.json').read())['sha256']
                    if 'ImageEditor.bin' in expected:
                        test_launcher=archive.extractfile('ImageEditor/ImageEditor').read()
                        if test_launcher!=(files.parents[1]/'packaging/start-linux.sh').read_bytes().replace(b'\r\n',b'\n'):
                            raise ValueError('Unexpected Linux launcher')
                    # Compare every shared file before starting the guest, including
                    # the app host that is renamed for the Linux entry script.
                    checks=build/'checks'
                    shared={}
                    for binary in checks.rglob('*'):
                        if not binary.is_file() or binary.suffix=='.pdb':continue
                        name=binary.relative_to(checks).as_posix()
                        if name=='ImageEditor' and test_launcher is not None:name+='.bin'
                        if name in expected:shared[name]=binary
                    core={'ImageEditor.dll','Editor.Engine.dll','Avalonia.Base.dll','SkiaSharp.dll','libSkiaSharp.so'}
                    if not core.issubset(shared) or len(shared)<223:
                        raise ValueError('Incomplete Linux test payload, rebuild the matching test runner')
                    for name,path in shared.items():
                        with path.open('rb') as binary:
                            if hashlib.file_digest(binary,'sha256').hexdigest().upper()!=expected[name].upper():
                                raise ValueError('Published and instrumented versions differ for '+name)
                    print('Matched',len(shared),'Linux test files with the release manifest',flush=True)
                for entry in archive:
                    if not entry.isfile() or not entry.name.startswith('ImageEditor/') or '..' in entry.name.split('/'):
                        raise ValueError('Unexpected package entry')
                    add('opt/app/'+entry.name[len('ImageEditor/'):],0o100000|(entry.mode&0o777),archive.extractfile(entry).read())
        add('qa/release',data=(digest+'\n').encode())
    else:
        tree(build/'linux','opt/app')
    if args.run in ('profile','launch','benchmark','bench48','extended','sustained','allocator','test','all','formats'):tree(build/'checks','opt/test',test_launcher)
    tree(files.parent/'Fixtures','opt/fixtures')
    for f in files.iterdir():
        if f.suffix=='.sh' or f.name.startswith('scenario'):
            add('qa/'+f.name,0o100755,f.read_bytes().replace(b'\r\n',b'\n'))
    add('opt/preview.imedproj',data=(files.parent/'Fixtures'/'preview-v0.1.imedproj').read_bytes())
    if (exchange/'cross.imedproj').is_file():add('opt/cross.imedproj',data=(exchange/'cross.imedproj').read_bytes())
    env=f'export SESSION={args.session} RUN={args.run} SOFTWARE={int(args.software)}\n'
    for routine in ('verify_images.py','verify_orientations.py'):
        add('qa/'+routine,data=(files.parent/routine).read_bytes())
    if args.mmap_kib:
        if args.run not in ('extended','sustained','allocator'):
            p.error('--mmap-kib applies to a repeated-use diagnostic')
        env+=f'export IE_TEST_MAP_BYTES={args.mmap_kib*1024}\n'
    add('qa/flags',data=env.encode())
    add('init',0o100755,b'#!/usr/bin/busybox sh\nexec /usr/bin/busybox sh /qa/init.sh\n')
    add('TRAILER!!!',0)
qemu=cache/'qemu'
cmd=[str(qemu/'qemu-system-x86_64.exe'),'-L',str(qemu/'share'),'-accel','tcg,thread=multi' if args.tcg else 'whpx',
     '-cpu','max' if args.tcg else 'host','-m',str(args.memory),'-smp','4','-nodefaults','-display','none','-nic','none','-no-reboot',
     '-serial','stdio','-kernel',str(root/'linux'),'-initrd',str(image),'-append','console=ttyS0 rdinit=/init panic=1 loglevel=3 random.trust_cpu=on']
log=build/'quality'/f'{args.os}-{args.session}-{args.memory}-{args.run}{args.extra}.log'
print('Running',log,flush=True)
start=time.monotonic()
with log.open('wb') as f:
    proc=subprocess.run(cmd,cwd=root,stdout=f,stderr=subprocess.STDOUT,timeout=args.seconds)
data=log.read_text(errors='replace')
match=re.search('PROJECT-TRANSFER=([A-Za-z0-9+/=]+)',data)
if match and len(match[1])<32768:
    project=base64.b64decode(match[1],validate=True)
    if project.startswith(b'PK') and not proc.returncode and 'GUEST-EXIT=0' in data:
        # Different GNOME sessions produce separate files, even on the same OS.
        target=build/'quality'/f'{args.os}-{args.session}-cross.imedproj'
        # Keep diagnostic reruns separate from the primary exchange files.
        if args.extra not in ('','-final'):
            target=log.with_suffix('.imedproj')
        target.write_bytes(project)
    data=data.replace(match[1],'<synthetic project>')
print('Elapsed',round(time.monotonic()-start),'s')
for line in data.splitlines()[-48:]:
    if not line.startswith(('PROJECT-TRANSFER=','SAMPLES ')):print(line[:480])
if proc.returncode or 'GUEST-EXIT=0' not in data:sys.exit(1)
