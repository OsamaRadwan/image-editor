using System.Reflection;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Editor.Core;
using Editor.Rendering;
using Editor.Desktop;

internal static partial class Program
{
    // The installed desktop may already have irreplaceable clipboard data. Exercise
    // the real Windows OLE bridges in memory, without calling Clipboard.Set/Clear.
    // This adapter is deliberately confined to tests of the pinned Avalonia build.
    static void ThroughOle(DataTransfer outgoing,string kind,Action<IDataTransfer> check)
    {
        var asm=Assembly.Load("Avalonia.Win32");
        Type TypeOf(string name)=>asm.GetType("Avalonia.Win32."+name,true)!;
        object Create(string name,object arg)=>Activator.CreateInstance(TypeOf(name),
            BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[arg],null)!;
        object ole=Create("DataTransferToOleDataObjectWrapper",outgoing);
        try
        {
            var formats=(ushort[])ole.GetType().GetProperty("FormatIds",
                BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!.GetValue(ole)!;
            Console.WriteLine("  Windows "+kind+" formats "+string.Join(',',formats));
            Expect(formats.Length>0);
            if(kind=="files")Expect(formats.Contains((ushort)15),"missing native HDROP");
            var contract=TypeOf("Win32Com.IDataObject");
            var runtime=typeof(MicroCom.Runtime.MicroComRuntime);
            var pointer=(IntPtr)runtime.GetMethod("GetNativeIntPtr")!.MakeGenericMethod(contract).Invoke(null,[ole,true])!;
            using var proxy=(IDisposable)MicroCom.Runtime.MicroComRuntime.CreateProxyFor(contract,pointer,true);
            using var output=(IDataTransfer)Create("OleDataObjectToDataTransferWrapper",proxy);
            check(output);
        }
        finally{(ole as IDisposable)?.Dispose();}
    }
    static DataTransfer FileList(int number,out List<string> paths)
    {
        var fileType=typeof(IStorageFile).Assembly.GetType("Avalonia.Platform.Storage.FileIO.BclStorageFile",true)!;
        var outgoing=new DataTransfer();
        paths=new List<string>();
        foreach(string name in new[]{"صورة test.png","still 02.jpg"}.Take(number))
        {
            string path=FileAt(name);
            File.Copy(Path.Combine(Fixtures,name.EndsWith(".png")?"edges.png":"progressive.jpg"),path,true);
            var storage=(IStorageFile)Activator.CreateInstance(fileType,
                BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[new FileInfo(path)],null)!;
            var entry=new DataTransferItem();
            entry.SetFile(storage);
            outgoing.Add(entry);
            paths.Add(path);
        }
        return outgoing;
    }
    static void WindowsTransfer()
    {
        var d=Import(File.ReadAllBytes(Path.Combine(Fixtures,"edges.png")));
        var size=d.Document.Source.Upright;
        using var frame=Paint.Render(d.FileName,d.Document.Source,d.Document.Recipe,size,clipboard:true);
        using var image=new Bitmap(PixelFormat.Bgra8888,AlphaFormat.Premul,frame.GetPixels(),
            new PixelSize(size.W,size.H),new Vector(96,96),frame.RowBytes);
        using var source=new DataTransfer();
        var item=new DataTransferItem();
        item.SetBitmap(image);source.Add(item);
        ThroughOle(source,"bitmap",output=>{
            using var copy=output.TryGetBitmap()??throw new InvalidDataException("OLE bitmap missing.");
            Expect(copy.PixelSize==image.PixelSize);
            using var recovered=ImageSource.Allocate(size);
            MainWindow.ReadClipboardBitmap(copy,recovered);
            var expected=frame.GetPixelSpan();
            var actual=recovered.GetPixelSpan();
            int alphamax=0,rgbmax=0;
            for(int i=0;i<expected.Length;i++)
            {
                int difference=Math.Abs((int)expected[i]-actual[i]);
                if(i%4==3)alphamax=Math.Max(alphamax,difference);
                else rgbmax=Math.Max(rgbmax,difference);
            }
            Console.WriteLine($"  {size} maximum alpha error {alphamax}, premultiplied color error {rgbmax}");
            Expect(alphamax==0&&rgbmax<=1);
        });
        foreach(int number in new[]{1,2})
        {
            using var outgoing=FileList(number,out var paths);
            ThroughOle(outgoing,"files",output=>{
                var received=output.TryGetFiles()?.ToArray()??throw new InvalidDataException("Missing OLE file list");
                try {Expect(received.Select(x=>x.TryGetLocalPath()).SequenceEqual(paths),"drop order and Unicode paths");}
                finally {foreach(var x in received)x.Dispose();}
            });
        }
        Console.WriteLine("PASS Windows single and multi-file OLE transfer with Unicode and spaces");
    }
}
