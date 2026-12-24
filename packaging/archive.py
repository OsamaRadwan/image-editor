"""Build portable archives with the Linux apphost executable bit set on any host."""
from pathlib import Path
import argparse, gzip, tarfile, zipfile

def archive(source: Path, output: Path, linux: bool):
    base = 'ImageEditor'
    files = sorted(p for p in source.rglob('*') if p.is_file())
    assert all(p.suffix != '.pdb' and not p.is_symlink() for p in files)
    if linux:
        with output.open('wb') as dest, gzip.GzipFile(filename='',mode='wb',compresslevel=8,fileobj=dest,mtime=0) as gz, tarfile.open(fileobj=gz,mode='w') as tar:
            for path in files:
                info = tar.gettarinfo(str(path), arcname=base + '/' + path.relative_to(source).as_posix())
                info.mode = 0o755 if path.name in ('ImageEditor', 'ImageEditor.bin', 'install-launcher.sh') else 0o644
                info.uid = info.gid = info.mtime = 0
                info.uname = info.gname = ''
                with path.open('rb') as f:
                    tar.addfile(info, f)
        with tarfile.open(output, 'r:gz') as tar:
            for executable in ('ImageEditor', 'ImageEditor.bin', 'install-launcher.sh'):
                assert tar.getmember('ImageEditor/' + executable).mode & 0o111
            assert len(tar.getmembers()) == len(files)
            for path in files:
                with tar.extractfile(base + '/' + path.relative_to(source).as_posix()) as f:
                    assert f.read() == path.read_bytes()
    else:
        with zipfile.ZipFile(output,'w',zipfile.ZIP_DEFLATED,compresslevel=8) as z:
            for path in files:
                entry=zipfile.ZipInfo(base + '/' + path.relative_to(source).as_posix())
                entry.create_system=0
                entry.external_attr=0x20
                z.writestr(entry,path.read_bytes(),compress_type=zipfile.ZIP_DEFLATED,compresslevel=8)
        with zipfile.ZipFile(output) as z:
            assert z.testzip() is None and len(z.namelist()) == len(files)
            assert 'ImageEditor/ImageEditor.exe' in z.namelist()

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('source', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--linux', action='store_true')
    args = parser.parse_args()
    archive(args.source,args.output,args.linux)
