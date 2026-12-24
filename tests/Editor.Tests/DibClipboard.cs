using System.Buffers.Binary;
using Editor.Desktop;
using Editor.Rendering;

internal static partial class Program
{
    static void DibClipboard()
    {
        static void Set(byte[] buffer,int offset,uint value)=>
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset),value);
        static byte[] Packed(bool topDown,bool straight)
        {
            var b=new byte[124+16];
            Set(b,0,124);Set(b,4,2);Set(b,8,topDown?0xfffffffe:2);
            Set(b,12,0x00200001);Set(b,16,3);Set(b,20,16);
            Set(b,40,0xff0000);Set(b,44,0xff00);Set(b,48,0xff);Set(b,52,0xff000000);Set(b,56,0x73524742);
            byte[] top=straight?[200,100,50,128,6,8,10,255]:[100,50,25,128,6,8,10,255];
            byte[] bottom=[0,0,0,0,72,51,27,255];
            top.CopyTo(b,topDown?124:132);
            bottom.CopyTo(b,topDown?132:124);
            return b;
        }
        foreach(bool topDown in new[]{true,false})
        foreach(bool straight in new[]{true,false})
        {
            byte[] b=Packed(topDown,straight),before=b.ToArray();
            using var image=MainWindow.DecodeDibV5(b);
            using var pixels=ImageSource.Allocate(new(2,2));
            MainWindow.ReadClipboardBitmap(image,pixels);
            byte[] expected=[100,50,25,128,6,8,10,255,0,0,0,0,72,51,27,255];
            Expect(pixels.GetPixelSpan().SequenceEqual(expected)&&before.SequenceEqual(b),
                "DIB row direction, alpha, channels or source changed");
        }
        var source=Packed(true,false);
        int invalid=0;
        foreach(int length in new[]{0,12,123,124,139,source.Length+4096})
        {
            var test=source.ToArray();Array.Resize(ref test,length);
            Reject(()=>{using var image=MainWindow.DecodeDibV5(test);});
            invalid++;
        }
        foreach(var (offset,value) in new (int,uint)[]{
            (0,40),(4,0),(4,32769),(4,0xffffffff),(8,0),(8,0x80000000),
            (12,0x00200002),(12,0x00180001),(16,1),(20,17),(32,1),
            (40,0xff),(44,0xffff),(48,0x00ff0000),(52,0),(56,0x4c494e4b),
            (112,124),(116,16),(120,1)})
        {
            var test=source.ToArray();Set(test,offset,value);
            Reject(()=>{using var image=MainWindow.DecodeDibV5(test);});
            invalid++;
        }
        Reject(()=>{using var image=MainWindow.DecodeDibV5(source,1);});
        Console.WriteLine($"PASS clipboard DIBV5 directions=2 alphaModes=2 rejected={invalid} budget=1");
    }
}
