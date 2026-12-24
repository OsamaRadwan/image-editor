using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Platform;
using ABitmap = Avalonia.Media.Imaging.Bitmap;
using NativeData = System.Runtime.InteropServices.ComTypes.IDataObject;
using WpfData = System.Windows.DataObject;
using WpfImage = System.Windows.Media.Imaging;
using WpfFormats = System.Windows.Media.PixelFormats;

// The interactive Windows clipboard is common to all desktops in the station.
// Exchange the stock OLE IDataObject through a transient, unique local moniker
// instead. Only the two public test images and their encoded pixels are involved.
internal static class Program
{
    [DllImport("ole32.dll")] static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] static extern void OleUninitialize();
    [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);
    [DllImport("ole32.dll",CharSet=CharSet.Unicode)] static extern int CreateItemMoniker(string delim,string name,out IMoniker result);
    [DllImport("ole32.dll")] static extern int CoWaitForMultipleHandles(uint flags,uint ms,uint count,nint[] handles,out uint result);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")] static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] static extern nuint GlobalSize(nint memory);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);

    static string PathOf(string name)=>Path.Combine(AppContext.BaseDirectory,name);
    static Type Win32(string name)=>Assembly.Load("Avalonia.Win32").GetType("Avalonia.Win32."+name,true)!;
    static object Wrapper(string type,object value)=>Activator.CreateInstance(Win32(type),
        BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,[value],null)!;
    static void Check(bool ok,string problem)
    {
        if(!ok) throw new InvalidDataException(problem);
    }

    // Stay in the originating STA and service real out-of-process GetData calls.
    static void Supply(object data,string mode)
    {
        var id=Guid.NewGuid().ToString("N");
        Marshal.ThrowExceptionForHR(GetRunningObjectTable(0,out var rot));
        Marshal.ThrowExceptionForHR(CreateItemMoniker("!","ImageEditorTest-"+id,out var key));
        int registration=rot.Register(1,data,key);
        try
        {
            var exe=Environment.ProcessPath!;
            Check(Path.GetFileName(exe).Equals("OleTransfer.exe",StringComparison.OrdinalIgnoreCase),"Use the test app host.");
            var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardError=true,RedirectStandardOutput=true};
            start.ArgumentList.Add(mode);
            start.ArgumentList.Add(id);
            using var peer=Process.Start(start)!;
            var messages=peer.StandardOutput.ReadToEndAsync();
            var error=peer.StandardError.ReadToEndAsync();
            try
            {
                Marshal.ThrowExceptionForHR(CoWaitForMultipleHandles(24,30000,1,[peer.Handle],out _));
                Console.Write(messages.GetAwaiter().GetResult());
                Console.Error.Write(error.GetAwaiter().GetResult());
                Check(peer.HasExited&&peer.ExitCode==0,"Independent reader failed for "+mode);
            }
            finally{if(!peer.HasExited)peer.Kill();}
        }
        finally
        {
            rot.Revoke(registration);
            GC.KeepAlive(data);
        }
    }

    static byte[] ReadContent(NativeData data,uint registeredFormat=0)
    {
        var format=registeredFormat!=0?registeredFormat:RegisterClipboardFormat("PNG");
        Check(format!=0,"PNG registration failed");
        var ask=new FORMATETC{cfFormat=unchecked((short)format),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
        Check(data.QueryGetData(ref ask)==0,"Missing native image format");
        data.GetData(ref ask,out var medium);
        try
        {
            Check(medium.tymed==TYMED.TYMED_HGLOBAL,"Unexpected transfer storage");
            int length=checked((int)GlobalSize(medium.unionmember));
            Check(length is >8 and <4_000_000,"Unexpected transfer length");
            var payload=new byte[length];
            var address=GlobalLock(medium.unionmember);
            Check(address!=0,"Missing image pixels");
            try{Marshal.Copy(address,payload,0,length);}
            finally{GlobalUnlock(medium.unionmember);}
            return payload;
        }
        finally{ReleaseStgMedium(ref medium);}
    }

    static (int w,int h,byte[] pixels) WindowsDecode(byte[] input)
    {
        using var stream=new MemoryStream(input);
        var decoder=WpfImage.BitmapDecoder.Create(stream,WpfImage.BitmapCreateOptions.IgnoreColorProfile,
            WpfImage.BitmapCacheOption.OnLoad);
        var frame=new WpfImage.FormatConvertedBitmap(decoder.Frames[0],WpfFormats.Pbgra32,null,0);
        int w=frame.PixelWidth,h=frame.PixelHeight;
        var buffer=new byte[checked(w*h*4)];
        frame.CopyPixels(buffer,4*w,0);
        return(w,h,buffer);
    }

    static (int w,int h,byte[] pixels) EditorDecode(object data)
    {
        var contract=Win32("Win32Com.IDataObject");
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(contract.Module.ModuleHandle);
        var p=Marshal.GetComInterfaceForObject(data,typeof(NativeData));
        using var proxy=(IDisposable)MicroCom.Runtime.MicroComRuntime.CreateProxyFor(contract,p,true);
        using var transfer=(IDataTransfer)Wrapper("OleDataObjectToDataTransferWrapper",proxy);
        var receive=typeof(Editor.Desktop.MainWindow).GetMethod("ReadWindowsTransfer",BindingFlags.NonPublic|BindingFlags.Static)!;
        var operation=(Task<ABitmap?>)receive.Invoke(null,[(IAsyncDataTransfer)transfer])!;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        if(!operation.IsCompleted)
        {
            _=operation.ContinueWith(_=>stop.Cancel(),TaskScheduler.Default);
            Avalonia.Threading.Dispatcher.UIThread.MainLoop(stop.Token);
        }
        if(!operation.IsCompleted)throw new TimeoutException("Clipboard conversion did not finish");
        using var result=operation.GetAwaiter().GetResult()??throw new InvalidDataException("Missing incoming image");
        int w=result.PixelSize.Width,h=result.PixelSize.Height;
        using var copy=Editor.Rendering.ImageSource.Allocate(new Editor.Core.SizeI(w,h));
        var read=typeof(Editor.Desktop.MainWindow).GetMethod("ReadClipboardBitmap",BindingFlags.NonPublic|BindingFlags.Static)!;
        read.Invoke(null,[result,copy]);
        return(w,h,copy.GetPixelSpan().ToArray());
    }

    static void Receive(string mode,string id)
    {
        Check(Guid.TryParseExact(id,"N",out _),"Test moniker must be a GUID");
        Marshal.ThrowExceptionForHR(GetRunningObjectTable(0,out var rot));
        Marshal.ThrowExceptionForHR(CreateItemMoniker("!","ImageEditorTest-"+id,out var key));
        Marshal.ThrowExceptionForHR(rot.GetObject(key,out var data));
        var name=mode switch {
            "dib24"=>"rgb24.bmp","dib32"=>"rgba32.bmp","dib8"=>"indexed.bmp","dib1"=>"mono.bmp",
            _=>"edges.png"};
        var source=File.ReadAllBytes(PathOf(name));
        var reference=WindowsDecode(source);
        if(mode.StartsWith("dib",StringComparison.Ordinal)){
            var blob=ReadContent((NativeData)data,8);
            Check(blob.AsSpan(0,source.Length-14).SequenceEqual(source.AsSpan(14)),"DIB contents changed in transit");
        }
        if(mode=="from-v5"){
            var input=ReadContent((NativeData)data,17);
            Check(input.Length>=124,"Incomplete DIBV5 stream");
        }
        var actual=mode=="to-wpf"?WindowsDecode(ReadContent((NativeData)data)):EditorDecode(data);
        Check(reference.w==actual.w&&reference.h==actual.h,"Wrong size");
        int alpha=0,rgb=0;
        for(int i=0;i<actual.pixels.Length;i++)
        {
            int d=Math.Abs((int)reference.pixels[i]-actual.pixels[i]);
            if(i%4==3)alpha=Math.Max(alpha,d);else rgb=Math.Max(rgb,d);
        }
        Check(alpha==0&&rgb<=1,$"{mode} alpha error {alpha}, color error {rgb}");
        Console.WriteLine($"PASS Windows OLE process transfer {mode} {actual.w}x{actual.h} max alpha {alpha} max premultiplied color {rgb}");
    }

    static void Run()
    {
        using var frame=new ABitmap(PathOf("edges.png"));
        using var source=new DataTransfer();
        var item=new DataTransferItem();
        item.SetBitmap(frame);source.Add(item);
        var ole=Wrapper("DataTransferToOleDataObjectWrapper",source);
        try
        {
            var contract=Win32("Win32Com.IDataObject");
            var pointer=(nint)typeof(MicroCom.Runtime.MicroComRuntime).GetMethod("GetNativeIntPtr")!
                .MakeGenericMethod(contract).Invoke(null,[ole,true])!;
            try
            {
                var native=Marshal.GetObjectForIUnknown(pointer);
                Supply(native,"to-wpf");
                var dibv5=ReadContent((NativeData)native,17);
                string format=System.Windows.DataFormats.GetDataFormat(17).Name;
                Check(dibv5.Length>=124,"Missing DIBV5");
                var packed=new WpfData();
                using var content=new MemoryStream(dibv5);
                packed.SetData(format,content,false);
                Supply(packed,"from-v5");
                Supply(native,"editor-both");
            }
            finally{Marshal.Release(pointer);}
        }
        finally{(ole as IDisposable)?.Dispose();}

        var png=new WpfData();
        using var encoded=new MemoryStream(File.ReadAllBytes(PathOf("edges.png")));
        png.SetData("PNG",encoded,false);
        Supply(png,"from-png");
        foreach(var (mode,name,bits) in new[]{("dib24","rgb24.bmp",24),("dib32","rgba32.bmp",32),
            ("dib8","indexed.bmp",8),("dib1","mono.bmp",1)})
        {
            var dib=new WpfData();
            var bmp=File.ReadAllBytes(PathOf(name));
            Check(bmp[0]=='B'&&bmp[1]=='M'&&BitConverter.ToUInt16(bmp,28)==bits,"Invalid bitmap fixture");
            using var raw=new MemoryStream(bmp[14..]); // CF_DIB omits the 14-byte BMP file header.
            dib.SetData(System.Windows.DataFormats.Dib,raw,false);
            Supply(dib,mode);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Marshal.ThrowExceptionForHR(OleInitialize(0));
        try
        {
            if(args.Length==0||args[0]!="to-wpf")
                AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false})
                    .UseSkia().SetupWithoutStarting();
            if(args.Length==0)Run();
            else if(args is ["to-wpf" or "editor-both" or "from-png" or "from-v5" or "dib24" or "dib32" or "dib8" or "dib1",_])Receive(args[0],args[1]);
            else throw new ArgumentException("Start the probe without arguments.");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{OleUninitialize();}
    }
}
