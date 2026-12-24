using System.IO.Compression;
using System.Buffers.Binary;
using System.Text.Json;
using Editor.Core;
using Editor.Rendering;
using static Editor.Core.Rules;

namespace Editor.Persistence;

public static class Package
{
    public static byte[] Serialize(Manifest m, string fonts)
    {
        Check(m,fonts);
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(m,Json);
        Require(bytes.Length<=16*MiB,S.ErrorManifestSize);
        return bytes;
    }
    public static Manifest Parse(byte[] bytes,string fonts)
    {
        using var schema=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=32});
        if(schema.RootElement.ValueKind!=JsonValueKind.Object||!schema.RootElement.TryGetProperty("schema",out var v)
            ||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out int version)|| version!=1)
            throw new ProjectVersionException(S.ErrorSchema);
        var m=JsonSerializer.Deserialize<Manifest>(bytes,Json)??throw new InvalidDataException(S.ErrorEmptyProject);
        if(m.Renderer!=1||m.FontSet!=fonts)throw new ProjectVersionException(S.ErrorCompatibility);
        Check(m,fonts);return m;
    }
    public static void Write(Stream output,string source,Manifest m,string fonts,CancellationToken token)
    {
        byte[] bytes=Serialize(m,fonts);
        using var archive=new ZipArchive(output,ZipArchiveMode.Create,true);
        using(var manifest=archive.CreateEntry("manifest.json",CompressionLevel.Fastest).Open())manifest.Write(bytes);
        using var original=File.OpenRead(source);
        using var image=archive.CreateEntry("source.image",CompressionLevel.NoCompression).Open();
        Require(Storage.Transfer(original,image,256*MiB,token)==m.Source.Sha256,S.ErrorTamper);
    }
    // Check the directory before ZipArchive can materialize a large number of entries.
    // Schema 1 is a single-volume classic ZIP (no ZIP64, archive comments or trailers).
    static void CheckDirectory(Stream input)
    {
        string error=S.ErrorEntries;
        Require(input.Length>=22,error);
        input.Position=input.Length-22;
        Span<byte> footer=stackalloc byte[22];
        input.ReadExactly(footer);
        var count=BinaryPrimitives.ReadUInt16LittleEndian(footer[10..]);
        var start=BinaryPrimitives.ReadUInt32LittleEndian(footer[16..]);
        var length=BinaryPrimitives.ReadUInt32LittleEndian(footer[12..]);
        Require(footer[..4].SequenceEqual("PK\x05\x06"u8)&&count is 2 or 3
            &&BinaryPrimitives.ReadUInt32LittleEndian(footer[4..])==0
            &&BinaryPrimitives.ReadUInt16LittleEndian(footer[8..])==count
            &&BinaryPrimitives.ReadUInt16LittleEndian(footer[20..])==0
            &&length<=65536&&start+(long)length==input.Length-22,error);
        input.Position=start;
        Span<byte> record=stackalloc byte[46];
        Span<byte> local=stackalloc byte[30];
        Span<byte> name=stackalloc byte[13];
        Span<byte> expected=stackalloc byte[13];
        var ranges=new List<(long start,long end)>();
        for(int i=0;i<count;i++)
        {
            input.ReadExactly(record);
            ushort flags=BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
            ushort method=BinaryPrimitives.ReadUInt16LittleEndian(record[10..]);
            int size=BinaryPrimitives.ReadUInt16LittleEndian(record[28..]);
            int meta=BinaryPrimitives.ReadUInt16LittleEndian(record[30..])+BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
            long offset=BinaryPrimitives.ReadUInt32LittleEndian(record[42..]);
            long packed=BinaryPrimitives.ReadUInt32LittleEndian(record[20..]);
            Require(record[..4].SequenceEqual("PK\x01\x02"u8)&&size is 12 or 13
                &&method is 0 or 8&&(flags&~0x080e)==0&&offset+30+size+packed<=start,error);
            input.ReadExactly(name[..size]);
            long next=input.Position+meta;
            input.Position=offset;input.ReadExactly(local);input.ReadExactly(expected[..size]);
            long end=input.Position+BinaryPrimitives.ReadUInt16LittleEndian(local[28..])+packed;
            Require(local[..4].SequenceEqual("PK\x03\x04"u8)&&end<=start
                &&BinaryPrimitives.ReadUInt16LittleEndian(local[26..])==size
                &&name[..size].SequenceEqual(expected[..size])&&record[8..12].SequenceEqual(local[6..10])
                &&((flags&8)!=0||record[16..28].SequenceEqual(local[14..26]))
                &&!ranges.Any(r=>r.start<end&&offset<r.end),S.ErrorIllegalEntry);
            ranges.Add((offset,end));
            input.Position=next;
        }
        Require(input.Position==input.Length-22,error);
        input.Position=0;
    }
    public static Manifest Read(string file,string? extractTo,string fonts,CancellationToken token=default)
    {
        using var stream=File.OpenRead(file);
        Require(stream.Length<=300*MiB,S.ErrorPackageSize);
        CheckDirectory(stream);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
        Require(zip.Entries.Count is 2 or 3,S.ErrorEntries);
        long bytes=0;
        var entries=new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
        foreach(var item in zip.Entries)
        {
            long max=item.FullName switch {"manifest.json"=>16*MiB,"source.image"=>256*MiB,"thumbnail.png"=>4*MiB,_=>0};
            Require(max>0&&item.Length is >0&&item.Length<=max&&entries.TryAdd(item.FullName,item)&&!item.IsEncrypted,S.ErrorIllegalEntry);
            bytes+=item.Length;
        }
        Require(bytes<=280*MiB&&entries.ContainsKey("manifest.json")&&entries.ContainsKey("source.image"),S.ErrorIncompleteProject);
        Manifest m;
        var manifest=entries["manifest.json"];
        using(var json=manifest.Open())
        using(var bytesIn=new MemoryStream((int)manifest.Length))
        {
            Storage.Transfer(json,bytesIn,manifest.Length,token,manifest.Crc32);
            m=Parse(bytesIn.GetBuffer(),fonts);
        }
        if(entries.TryGetValue("thumbnail.png",out var thumbnail))
        {
            using var thumb=thumbnail.Open();Storage.Transfer(thumb,Stream.Null,thumbnail.Length,token,thumbnail.Crc32);
        }
        Require(entries["source.image"].Length==m.Source.Bytes,S.ErrorSourceSize);
        using(var original=entries["source.image"].Open())
        using(var output=extractTo==null?Stream.Null:new FileStream(extractTo,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            Require(Storage.Transfer(original,output,m.Source.Bytes,token,entries["source.image"].Crc32)==m.Source.Sha256,S.ErrorSourceVerification);
            if(output is FileStream dest)dest.Flush(true);
        }
        if(extractTo!=null)
        {
            var source=ImageSource.Inspect(extractTo,m.Source.Name,m.Source.Sha256);
            Require(source==m.Source,S.ErrorSourceMismatch);
            m=m with{Source=source};
        }
        return m;
    }
}

public sealed class ProjectVersionException(string message) : Exception(message);
