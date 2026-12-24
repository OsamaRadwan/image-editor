using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Editor.Persistence;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Editor.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool software=args.Contains("--software"),smoke=args.Contains("--smoke-test");
        bool diagnostic=smoke&&(args.Contains("--inspect-window")||args.Contains("--launch-only"));
        var paths=new List<string>();
        foreach(var argument in args)
        {
            if(argument is "--software" or "--smoke-test" or "--inspect-window" or "--launch-only"||
                string.IsNullOrWhiteSpace(argument)||argument.Contains("://",StringComparison.Ordinal))continue;
            try{paths.Add(Path.GetFullPath(argument));}
            catch(Exception error) when(error is ArgumentException or NotSupportedException or PathTooLongException){ }
        }
        using var instance=smoke?null:new UserInstance();
        if(instance!=null&&!instance.IsFirst&&instance.Send(paths.ToArray()))return 0;
        if(OperatingSystem.IsLinux()&&string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            Console.Error.WriteLine("Image Editor needs an X11 display. Start X11 or enable XWayland in your desktop session.");
            return 2;
        }
        string? profile=null;
        try
        {
            if(diagnostic)
            {
                profile=Directory.CreateTempSubdirectory("ImageEditorInspect-").FullName;
                App.WindowFactory=launch=>new MainWindow(launch,Locations.Under(profile)){
                    LaunchOnly=args.Contains("--launch-only"),ShowInTaskbar=false,ShowActivated=!args.Contains("--launch-only")};
            }
            return Build(software).AfterSetup(_=>{
                if(instance?.IsFirst==true)instance.Listen();
            }).StartWithClassicDesktopLifetime(smoke&&!diagnostic?["--smoke-test",..paths]:paths.ToArray());
        }
        catch(Exception error) when(error.Message.Contains("XOpenDisplay",StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Cannot open the X11 display. Check the desktop display permissions and XWayland.");
            return 2;
        }
        finally
        {
            if(profile!=null&&Path.GetDirectoryName(profile)==Path.TrimEndingDirectorySeparator(Path.GetTempPath())&&
                Path.GetFileName(profile).StartsWith("ImageEditorInspect-",StringComparison.Ordinal))
            {
                try {Directory.Delete(profile,true);}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
            }
        }
    }
    public static AppBuilder Build(bool software=false)
    {
        // If the Linux session has explicitly disabled hardware acceleration, skip GL
        // initialization and the memory cost of running a second software rasterizer.
        if(OperatingSystem.IsLinux()&&
           (Environment.GetEnvironmentVariable("LIBGL_ALWAYS_SOFTWARE")?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on" ||
            Environment.GetEnvironmentVariable("GALLIUM_DRIVER") is "llvmpipe" or "softpipe"))software=true;
        var app=AppBuilder.Configure<App>().UsePlatformDetect()
            .With(new SkiaOptions{MaxGpuResourceSizeBytes=(OperatingSystem.IsWindows()?16:12)*1024*1024});
        var linux=new X11PlatformOptions{EnableIme=true,WmClass="ImageEditor"};
        var windows=new Win32PlatformOptions {
            CompositionMode=software?[Win32CompositionMode.RedirectionSurface]:
                [Win32CompositionMode.LowLatencyDxgiSwapChain,Win32CompositionMode.DirectComposition,Win32CompositionMode.RedirectionSurface]
        };
        if(software)
        {
            linux.RenderingMode=[X11RenderingMode.Software];
            windows.RenderingMode=[Win32RenderingMode.Software];
        }
        return app.With(linux).With(windows);
    }
}

internal sealed class UserInstance : IDisposable
{
    readonly string name;
    readonly Mutex gate;
    readonly CancellationTokenSource done=new();
    public bool IsFirst {get;}
    internal UserInstance()
    {
        var id=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)+"|"+Environment.UserName;
        name="ImageEditor-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..24];
        gate=new Mutex(true,name,out bool first);IsFirst=first;
    }
    public bool Send(string[] paths)
    {
        try
        {
            using var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous);
            pipe.Connect(3500);
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(paths);
            if(bytes.Length>128*1024)return false;
            pipe.Write(BitConverter.GetBytes(bytes.Length));pipe.Write(bytes);pipe.Flush();
            using var timeout=new CancellationTokenSource(3500);
            byte[] ack=new byte[1];pipe.ReadExactlyAsync(ack,timeout.Token).AsTask().GetAwaiter().GetResult();
            return ack[0]==1;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException){return false;}
    }
    public void Listen()=>_=Serve(done.Token);
    async Task Serve(CancellationToken token)
    {
        while(!token.IsCancellationRequested)
        {
            try
            {
                using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(3500);
                var size=new byte[4];await server.ReadExactlyAsync(size,limit.Token);
                int n=BitConverter.ToInt32(size);
                if(n is <=0 or >128*1024)continue;
                var data=new byte[n];await server.ReadExactlyAsync(data,limit.Token);
                string[]? paths=JsonSerializer.Deserialize<string[]>(data);
                if(paths==null||paths.Length>256||paths.Any(p=>string.IsNullOrWhiteSpace(p)||!Path.IsPathFullyQualified(p)||p.Contains('\0')))continue;
                // Acknowledge only requests accepted by a live window. A sender can still
                // open independently (under the same project locks) during shutdown.
                bool accepted=await Dispatcher.UIThread.InvokeAsync(()=>
                    Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime {MainWindow: MainWindow window}
                    &&window.TryReceive(paths),DispatcherPriority.Normal,limit.Token);
                await server.WriteAsync(new byte[]{accepted?(byte)1:(byte)0},limit.Token);
                await server.FlushAsync(limit.Token);
            }
            catch(OperationCanceledException) when(token.IsCancellationRequested){return;}
            catch(OperationCanceledException){ }
            catch(Exception e) when(e is IOException or JsonException or ArgumentException){if(!token.IsCancellationRequested)await Task.Delay(100,token);}
        }
    }
    public void Dispose(){done.Cancel();done.Dispose();if(IsFirst)gate.ReleaseMutex();gate.Dispose();}
}
