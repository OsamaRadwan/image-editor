"""Decode the editor's outputs with Pillow, independent of the Skia code path."""
from pathlib import Path
from PIL import Image
import json,sys
root=Path(sys.argv[1])
fixtures=Path(sys.argv[2]) if len(sys.argv)>2 else Path(__file__).parent/'Fixtures'
ref=json.loads((fixtures/'reference.json').read_bytes())
checked=0
for prefix in ['edges','progressive','display-p3']:
    for mode,ext,fmt in [('Png','png','PNG'),('Jpeg','jpg','JPEG'),('WebpLossy','webp','WEBP'),('WebpLossless','webp','WEBP')]:
        path=root/(prefix+'-'+mode+'.'+ext)
        data=path.read_bytes()
        with Image.open(path) as dest:
            assert dest.format==fmt and dest.size==(192,120), path
            assert not dest.getexif() and 'xmp' not in dest.info, path
            assert b'private-location-test' not in data and b'v1 synthetic camera' not in data
            if fmt=='WEBP':
                assert (b'VP8L' if mode=='WebpLossless' else b'VP8 ') in data
            pixels=dest.convert('RGBA')
            if prefix=='edges':
                src=Image.open(fixtures/'edges.png').convert('RGBA')
                white=Image.new('RGBA',dest.size,(243,225,199,255))
                matte=Image.alpha_composite(white,src)
                merged=Image.alpha_composite(white,pixels)
                if fmt!='JPEG':assert src.getchannel('A').tobytes()==pixels.getchannel('A').tobytes(),path
                else:assert pixels.getchannel('A').getextrema()==(255,255),path
                diffs=[]
                for y in range(3,96):
                    for x in range(8,178):
                        if x%48<6 or x%48>42 or not 15<src.getpixel((x,y))[3]<240:continue
                        diffs.append(max(abs(a-b) for a,b in zip(matte.getpixel((x,y)),merged.getpixel((x,y)))))
                assert len(diffs)>300
                worst=sorted(diffs)[len(diffs)*99//100]
                limit=16 if mode in ('Jpeg','WebpLossy') else 2
                print(mode,'composited edge p99 error',worst)
                assert worst<=limit,(path,worst)
            else:
                expected=ref['p3' if prefix=='display-p3' else 'raw']
                for i,color in enumerate(expected):
                    rgb=pixels.getpixel((24+48*i,30))[:3]
                    assert max(abs(a-b) for a,b in zip(rgb,color))<=(9 if mode in ('Jpeg','WebpLossy') else 3),(path,color,rgb)
            checked+=1
print('PASS independent decode, dimensions, profile colors, metadata, alpha and edge checks for',checked,'outputs')
