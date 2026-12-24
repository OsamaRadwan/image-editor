using Editor.Core;
using System.Buffers.Binary;
using System.IO.Compression;
using SkiaSharp;
using static Editor.Core.Rules;

namespace Editor.Rendering;

// Inspect metadata before calling a decoder. In particular, native codecs can ignore
// unsupported profiles and animation chunks and still return plausible first-frame pixels.
internal static class Containers
{
    const int MetadataLimit=4*1024*1024;
    static string Animated=>S.ErrorAnimationHint;
    static string Corrupt=>S.ErrorContainer;
    static string Color=>S.ErrorProfile;
    static readonly uint[] CrcTable=Enumerable.Range(0,256).Select(i=>{
        uint c=(uint)i;
        for(int b=0;b<8;b++)c=(c&1)!=0?0xedb88320^(c>>1):c>>1;
        return c;
    }).ToArray();
    internal static uint Crc(uint crc,ReadOnlySpan<byte> data)
    {
        foreach(byte b in data)crc=CrcTable[(byte)(crc^b)]^(crc>>8);
        return crc;
    }
    static byte[] Read(Stream stream,long count)
    {
        Require(count is >=0 and <=MetadataLimit,S.ErrorMetadata);
        byte[] bytes=new byte[(int)count];
        stream.ReadExactly(bytes);return bytes;
    }
    static void Icc(byte[] bytes)
    {
        Require(bytes.Length>=132&&BinaryPrimitives.ReadUInt32BigEndian(bytes)==bytes.Length&&
            bytes.AsSpan(36,4).SequenceEqual("acsp"u8)&&
            (bytes.AsSpan(16,4).SequenceEqual("RGB "u8)||bytes.AsSpan(16,4).SequenceEqual("GRAY"u8)),Color);
        using var profile=SKColorSpace.CreateIcc(bytes);
        Require(profile!=null,Color);
    }
    static byte[] Unpack(byte[] chunk,int start)
    {
        using var compressed=new MemoryStream(chunk,start,chunk.Length-start,false);
        using var zlib=new ZLibStream(compressed,CompressionMode.Decompress);
        return Persistence.Storage.ReadBytes(zlib,MetadataLimit);
    }
    static void Metadata(ReadOnlySpan<byte> data)
    {
        Require(!data.StartsWith("MPF\0"u8)&&data.IndexOf("hdrgm:"u8)<0&&data.IndexOf("GainMap"u8)<0&&
            data.IndexOf("urn:iso:std:iso:ts:21496"u8)<0,S.ErrorGainMap);
    }
    public static bool Check(Stream stream)
    {
        Span<byte> header=stackalloc byte[26];
        stream.ReadExactly(header);stream.Position=0;
        if((header[0]==137&&header[1..8].SequenceEqual("PNG\r\n\u001a\n"u8)))
        {
            Png(stream);
            return false;
        }
        if(header[..4].SequenceEqual("RIFF"u8)&&header[8..12].SequenceEqual("WEBP"u8))
        {
            Webp(stream);
            return false;
        }
        if(header[0]==255&&header[1]==216)return Jpeg(stream);
        Require(header[..2].SequenceEqual("BM"u8),ImageSource.Formats);
        uint offset=BinaryPrimitives.ReadUInt32LittleEndian(header[10..]);
        uint dib=BinaryPrimitives.ReadUInt32LittleEndian(header[14..]);
        Require(dib is 12 or 40 or 52 or 56 or 64 or 108 or 124&&offset>=14+dib&&offset<stream.Length,S.ErrorBitmapHeader);
        if(dib>=108)
        {
            stream.Position=70;stream.ReadExactly(header[..4]);
            var kind=BinaryPrimitives.ReadUInt32LittleEndian(header);
            Require(kind!=0x4c494e4b,S.ErrorLinkedProfile);
            if(kind==0x4d424544)
            {
                Require(dib==124,Color);
                stream.Position=126;stream.ReadExactly(header[..8]);
                stream.Position=14L+BinaryPrimitives.ReadUInt32LittleEndian(header);
                Icc(Read(stream,BinaryPrimitives.ReadUInt32LittleEndian(header[4..])));
            }
        }
        return false;
    }

    static void Png(Stream stream)
    {
        stream.Position=8;
        Span<byte> h=stackalloc byte[8];
        byte[] buffer=new byte[65536];
        bool idat=false,icc=false;
        long metadata=0;
        for(int i=0;i<100000&&stream.Position+12<=stream.Length;i++)
        {
            stream.ReadExactly(h);
            uint size=BinaryPrimitives.ReadUInt32BigEndian(h);
            var tag=h[4..];
            Require(stream.Position+size+4<=stream.Length,Corrupt);
            Require(!tag.SequenceEqual("acTL"u8)&&!tag.SequenceEqual("fcTL"u8)&&!tag.SequenceEqual("fdAT"u8),Animated);
            Require(!tag.SequenceEqual("mDCV"u8)&&!tag.SequenceEqual("cLLI"u8),S.ErrorHdrPng);
            Require(tag.SequenceEqual("IHDR"u8)==(i==0),Corrupt);
            if(!tag.SequenceEqual("IDAT"u8))metadata+=size;
            Require(metadata<=16*MiB,S.ErrorMetadata);
            uint crc=Crc(uint.MaxValue,tag);
            if(i==0||tag.SequenceEqual("iCCP"u8)||tag.SequenceEqual("cICP"u8)||tag.SequenceEqual("zTXt"u8)||tag.SequenceEqual("iTXt"u8))
            {
                var bytes=Read(stream,size);crc=Crc(crc,bytes);
                if(i==0)
                {
                    Require(size==13,Corrupt);
                    Require(bytes[8]<=8,S.ErrorPngDepth);
                }
                else if(tag.SequenceEqual("cICP"u8))
                    Require(bytes.AsSpan().SequenceEqual(new byte[]{1,13,0,1}),S.ErrorHdr);
                else
                {
                    int nul=Array.IndexOf(bytes,(byte)0);
                    Require(nul is >0 and <=79&&nul+2<=bytes.Length,Corrupt);
                    if(tag.SequenceEqual("iTXt"u8))
                    {
                        Require(nul+3<bytes.Length&&bytes[nul+1]<=1&&bytes[nul+2]==0,Corrupt);
                        int lang=Array.IndexOf(bytes,(byte)0,nul+3);
                        int text=lang<0?-1:Array.IndexOf(bytes,(byte)0,lang+1);
                        Require(text>=0,Corrupt);
                        if(bytes[nul+1]==1)Metadata(Unpack(bytes,text+1));else Metadata(bytes.AsSpan(text+1));
                    }
                    else
                    {
                        Require(bytes[nul+1]==0,Corrupt);
                        var raw=Unpack(bytes,nul+2);
                        if(tag.SequenceEqual("iCCP"u8)){Require(!icc&&!idat,Color);icc=true;Icc(raw);}
                        else Metadata(raw);
                    }
                }
            }
            else
            {
                long remaining=size;
                while(remaining>0)
                {
                    Span<byte> part=buffer.AsSpan(0,(int)Math.Min(buffer.Length,remaining));
                    stream.ReadExactly(part);crc=Crc(crc,part);remaining-=part.Length;
                }
            }
            bool end=tag.SequenceEqual("IEND"u8);
            idat|=tag.SequenceEqual("IDAT"u8);
            stream.ReadExactly(h[..4]);
            Require(BinaryPrimitives.ReadUInt32BigEndian(h)==~crc,Corrupt);
            if(end){Require(size==0&&idat&&stream.Position==stream.Length,Corrupt);return;}
        }
        throw new InvalidDataException(Corrupt);
    }

    static void Webp(Stream stream)
    {
        stream.Position=4;Span<byte> h=stackalloc byte[8];stream.ReadExactly(h);
        Require(BinaryPrimitives.ReadUInt32LittleEndian(h)+8L==stream.Length,Corrupt);
        int frames=0,n=0;bool profile=false,needsProfile=false;
        while(stream.Position+8<=stream.Length)
        {
            Require(++n<100000,Corrupt);
            stream.ReadExactly(h);
            uint length=BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
            long next=stream.Position+length+(length&1);
            var tag=h[..4];
            Require(next<=stream.Length,Corrupt);
            Require(!tag.SequenceEqual("ANIM"u8)&&!tag.SequenceEqual("ANMF"u8),Animated);
            if(tag.SequenceEqual("VP8X"u8))
            {
                Require(n==1&&length==10,Corrupt);
                int flags=stream.ReadByte();Require((flags&2)==0,Animated);needsProfile=(flags&32)!=0;
            }
            else if(tag.SequenceEqual("VP8 "u8)||tag.SequenceEqual("VP8L"u8))frames++;
            else if(tag.SequenceEqual("ICCP"u8)){Require(!profile,Color);Icc(Read(stream,length));profile=true;}
            else if(tag.SequenceEqual("XMP "u8))Metadata(Read(stream,length));
            stream.Position=next;
        }
        Require(stream.Position==stream.Length&&frames==1&&needsProfile==profile,Corrupt);
    }

    static bool Jpeg(Stream stream)
    {
        stream.Position=2;
        bool frame=false,progressive=false,scan=false;
        var parts=new SortedDictionary<int,byte[]>();
        int total=0,limit=0,markers=0;
        byte[] buffer=new byte[65536];
        Span<byte> pair=stackalloc byte[2];
        while(stream.Position<stream.Length)
        {
            Require(++markers<1000000,Corrupt);
            if(scan)
            {
                int n=stream.Read(buffer);
                int pos=buffer.AsSpan(0,n).IndexOf((byte)255);
                if(pos<0)continue;
                // Skip stuffed FF/00 values and restart markers without seeking per byte pair.
                while(pos+1<n&&(buffer[pos+1]==0||buffer[pos+1] is >=0xd0 and <=0xd7))
                {
                    int next=buffer.AsSpan(pos+2,n-pos-2).IndexOf((byte)255);
                    if(next<0){pos=-1;break;}
                    pos+=2+next;
                }
                if(pos<0)continue;
                stream.Position+=pos-n;
            }
            Require(stream.ReadByte()==255,Corrupt);
            int tag;do tag=stream.ReadByte();while(tag==255);
            if(scan&&(tag==0||tag is >=0xd0 and <=0xd7))continue;
            if(tag==0xd9)
            {
                Require(frame&&scan,Corrupt);
                if(stream.Position<stream.Length)
                {
                    int prev=-1,n;
                    while((n=stream.Read(buffer))>0)
                    {
                        Require(!(prev==255&&buffer[0]==216)&&buffer.AsSpan(0,n).IndexOf(new byte[]{255,216})<0,Animated);
                        prev=buffer[n-1];
                    }
                }
                Require(parts.Count==total,Color);
                if(total>0)Icc(parts.Values.SelectMany(b=>b).ToArray());
                return progressive;
            }
            Require(tag is not (0xd8 or -1),Corrupt);
            stream.ReadExactly(pair);
            int length=BinaryPrimitives.ReadUInt16BigEndian(pair)-2;
            Require(length>=0&&stream.Position+length<=stream.Length,Corrupt);
            long end=stream.Position+length;
            if(tag is >=0xc0 and <=0xcf and not (0xc4 or 0xc8 or 0xcc))
            {
                Require(!frame&&length>=6&&stream.ReadByte()==8,S.ErrorJpegDepth);
                stream.Position+=4;
                Require(stream.ReadByte() is 1 or 3,S.ErrorCmyk);
                frame=true;progressive=tag is 0xc2 or 0xca;
            }
            else if(tag is 0xe1 or 0xe2)
            {
                var segment=Read(stream,length);
                Metadata(segment);
                if(tag==0xe2&&segment.AsSpan().StartsWith("ICC_PROFILE\0"u8))
                {
                    Require(length>14,Color);
                    int index=segment[12],count=segment[13];limit+=length;
                    Require((total==0||total==count)&&index>=1&&index<=count&&limit<=MetadataLimit&&parts.TryAdd(index,segment[14..]),Color);
                    total=count;
                }
            }
            if(tag==0xda){Require(frame,Corrupt);scan=true;}
            stream.Position=end;
        }
        throw new InvalidDataException(Corrupt);
    }
}
