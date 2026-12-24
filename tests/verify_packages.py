"""Check both distributions in place without unpacking extra copies."""
from argparse import ArgumentParser
from hashlib import sha256
from pathlib import Path
import json
import tarfile
import zipfile

def require(ok, problem):
    if not ok:
        raise ValueError(problem)

def check(folder, rid):
    contents = {}
    identifiers = {}
    sizes = []
    home = str(Path.home())
    # A release file must never embed the account's local profile path.
    home_bytes = [home.encode(enc) for enc in ('utf-8','utf-16le')] if len(home) >= 7 else []
    start = 'ImageEditor/'
    app = 'ImageEditor.exe' if rid == 'win-x64' else 'ImageEditor'
    def examine(name, data):
        require(name.startswith(start) and '..' not in Path(name).parts and name not in contents, name)
        require(not name.endswith(('.pdb','.cs','.imedproj')), 'Unexpected package contents')
        sizes.append(len(data))
        contents[name] = sha256(data).hexdigest().upper()
        key=name[len(start):]
        require(not any(prefix in data for prefix in home_bytes), 'Build profile path found in '+key)
        if key in ('ImageEditor.dll', 'Editor.Engine.dll', 'ar/Editor.Engine.resources.dll'):
            require(b'.pdb' not in data.lower() and b'ImageEditor.Build' not in data,
                    'Release DLL carries a local build path or debug record: '+key)
        if key in ('build.json','ImageEditor.runtimeconfig.json','ImageEditor.deps.json'):
            identifiers[key] = json.loads(data)
        if key == app:
            if rid == 'win-x64':
                require(data.startswith(b'MZ'), 'Wrong Windows apphost')
            else:
                launcher = (Path(__file__).resolve().parents[1] / 'packaging/start-linux.sh').read_bytes().replace(b'\r\n', b'\n')
                require(data == launcher and data.startswith(b'#!/bin/sh\n') and b'\r' not in data,
                        'Wrong Linux launcher')
        if key == 'ImageEditor.bin':
            require(rid == 'linux-x64' and data.startswith(b'\x7fELF\x02\x01') and data[18:20] == b'\x3e\x00',
                    'Expected an x86-64 Linux executable')
    paths = list(folder.glob('ImageEditor-*-'+rid+('.zip' if rid=='win-x64' else '.tar.gz')))
    require(len(paths)==1, f'Expected one {rid} archive')
    if rid=='win-x64':
        with zipfile.ZipFile(paths[0]) as archive:
            for item in archive.infolist():
                examine(item.filename, archive.read(item))
    else:
        with tarfile.open(paths[0],'r:gz') as archive:
            for item in archive:
                require(item.isfile(), 'Unexpected archive item')
                if item.name in (start+app,start+'ImageEditor.bin',start+'install-launcher.sh'):
                    require(item.mode & 0o111, 'Missing executable permission')
                with archive.extractfile(item) as f:
                    examine(item.name,f.read())
    manifest=identifiers['build.json']
    runtime=identifiers['ImageEditor.runtimeconfig.json']['runtimeOptions']['includedFrameworks'][0]
    require(runtime['version']==manifest['runtime']=='10.0.16','Wrong or missing runtime')
    require(manifest['rid']==rid and manifest['selfContained'] and manifest['configuration']=='Release','Unexpected target')
    require(manifest['version']=='1.0.0','Version mismatch')
    require(manifest.get('readyToRun') is True, 'Missing precompiled program declaration')
    for component in ('ImageEditor','Editor.Engine'):
        require(component+'/'+manifest['version'] in identifiers['ImageEditor.deps.json']['libraries'],'Assembly version')
    require(paths[0].stat().st_size<=100*1024*1024,'Over 100 MiB compressed')
    require(set(contents)=={start+path for path in manifest['sha256']}|{start+'build.json'},'Manifest has missing or additional entries')
    require(start+'ar/Editor.Engine.resources.dll' in contents,'Missing Arabic language resources')
    require(all(start+'Notices/'+file in contents for file in ['README.txt','avalonia-LICENSE.txt','harfbuzzsharp-LICENSE.txt','skiasharp-LICENSE.txt']),'Notices missing')
    require(start+'Getting started.txt' in contents and start+'ImageEditor.png' in contents,'Instructions or icon missing')
    if rid=='linux-x64':
        require(start+'install-launcher.sh' in contents and start+'ImageEditor.bin' in contents,
                'Missing Linux launcher or native executable')
    require(not any('Headless' in name or 'Editor.Tests' in name for name in contents),'Test dependency in release')
    require(len(manifest['fonts'])==4 and start+'Notices/Noto-OFL.txt' in contents,'Font declaration')
    for path,digest in manifest['sha256'].items():
        require(contents[start+path]==digest,'Wrong digest '+path)
    for name in (app,'ImageEditor.dll','Editor.Engine.dll','Avalonia.Desktop.dll','SkiaSharp.dll','HarfBuzzSharp.dll'):
        require(start+name in contents,'Missing '+name)
    for name in ('libSkiaSharp','libHarfBuzzSharp'):
        require(start+name+('.dll' if rid=='win-x64' else '.so') in contents,'Missing native rendering library')
    if rid=='win-x64' and (folder/'Windows').is_dir():
        disk={start+p.relative_to(folder/'Windows').as_posix():sha256(p.read_bytes()).hexdigest().upper()
              for p in (folder/'Windows').rglob('*') if p.is_file()}
        require(contents==disk,'The unpacked application does not match the Windows ZIP')
    print(f"PASS {rid} • {len(contents)} files • {paths[0].stat().st_size} bytes compressed, {sum(sizes)} expanded • runtime {runtime['version']}")

def main():
    parser=ArgumentParser()
    parser.add_argument('folder',type=Path,nargs='?',default=Path(__file__).parent.parent/'dist')
    folder=parser.parse_args().folder.resolve()
    listed=set()
    for line in (folder/'SHA256SUMS.txt').read_text().splitlines():
        digest,name=line.split('  ',1)
        require(name==Path(name).name and name not in listed,'Unexpected checksum path')
        listed.add(name)
        require(sha256((folder/name).read_bytes()).hexdigest()==digest,'Wrong digest '+name)
        print('PASS',name,'SHA-256')
    targets={'ImageEditor-1.0.0-win-x64.zip','ImageEditor-1.0.0-linux-x64.tar.gz'}
    if (folder/'ImageEditor-Setup.exe').exists():
        targets.add('ImageEditor-Setup.exe')
        require((folder/'ImageEditor-Setup.exe').stat().st_size<=100*1024*1024,'Setup exceeds goal')
    require(listed==targets,'Checksum list is incomplete')
    for rid in ('win-x64','linux-x64'):
        check(folder,rid)

if __name__=='__main__':
    main()
