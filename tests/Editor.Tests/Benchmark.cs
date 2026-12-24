using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Skia;
using Avalonia.Platform;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using System.Collections.Concurrent;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Editor.Core;
using Editor.Desktop;
using Editor.Desktop.Text;
using Editor.Export;
using Editor.Persistence;
using Editor.Rendering;
using SkiaSharp;

internal static partial class Program
{
    // A render-thread timestamp follows the photo draw operation on the real backend.
    // It quantifies submission latency separately from refresh cadence (not scanout).
    sealed class SamplePresentation(Rect bounds,Action<ImmediateDrawingContext> sample):ICustomDrawOperation
    {
        public Rect Bounds=>bounds;
        int delivered;
        public bool HitTest(Point point)=>false;
        public IntersectionResult HitTest(Avalonia.Media.Geometry geometry)=>IntersectionResult.Empty;
        public bool Equals(ICustomDrawOperation? other)=>ReferenceEquals(this,other);
        public void Dispose(){ }
        public void Render(ImmediateDrawingContext context)
        {
            if(Interlocked.Exchange(ref delivered,1)==0)sample(context);
        }
    }
    [DllImport("user32.dll")]
    static extern uint GetGuiResources(IntPtr process,uint kind);

    static int Benchmark(string[] args)
    {
        bool software=args.Contains("--software"),large=args.Contains("--48"),panOnly=args.Contains("--pan-only");
        App.WindowFactory=_=>{
            var window=new MainWindow([],Loc){ShowInTaskbar=false,ShowActivated=false,Width=1180,Height=770};
            window.WorkspaceReady+=async ()=>{
                int status=0;
                try
                {
                    int repetitions=args.Contains("--allocator-use")?500:args.Contains("--sustained-use")?200:
                        args.Contains("--extended-use")?50:10;
                    if(repetitions==500&&!OperatingSystem.IsLinux())throw new PlatformNotSupportedException("Requires Linux with glibc.");
                    await Measure(window,large,software,panOnly,args.Contains("--profile"),repetitions);
                }
                catch(Exception ex){Console.Error.WriteLine(ex);status=1;}
                finally
                {
                    Paint.Dispose();
                    if(Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
                        lifetime.Shutdown(status);
                }
            };
            return window;
        };
        var builder=Editor.Desktop.Program.Build(software);
        if(panOnly&&OperatingSystem.IsWindows())
        {
            int memory=int.Parse(Environment.GetEnvironmentVariable("IE_PAN_MB")??"12");
            var backend=Enum.Parse<Win32CompositionMode>(Environment.GetEnvironmentVariable("IE_PAN_MODE")??"DirectComposition");
            Console.WriteLine($"Mode {backend} with {memory} MiB cache");
            var settings=new Win32PlatformOptions{CompositionMode=[backend]};
            if(software)settings.RenderingMode=[Win32RenderingMode.Software];
            builder=builder.With(settings).With(new SkiaOptions{MaxGpuResourceSizeBytes=memory*1024*1024});
        }
        return builder.StartWithClassicDesktopLifetime([]);
    }
    // Deterministic synthetic image with smooth areas, edges and local high frequency detail.
    // JPEG is written to disk before timing, with a separate retained source for each iteration.
    static string MakeReference(int width)
    {
        var size=new SizeI(width,width*3/4);
        var path=FileAt("Reference.jpg");
        using(var image=ImageSource.Allocate(size))
        {
            Span<byte> pixels=image.GetPixelSpan();
            uint random=923874;
            for(int y=0;y<size.H;y++)
            {
                int i=image.RowBytes*y;
                for(int x=0;x<size.W;x++,i+=4)
                {
                    random=unchecked(random*1664525+1013904223);
                    int noise=(int)(random>>28);
                    int structure=((x/58+y/158)%6)*9;
                    pixels[i]=(byte)(45+155*y/size.H+noise);
                    pixels[i+1]=(byte)(28+132*x/size.W+structure+noise);
                    pixels[i+2]=(byte)(22+145*((x+y)%size.W)/size.W+structure+noise);
                    pixels[i+3]=255;
                }
            }
            using var file=File.Create(path);
            Renderer.Encode(image,new(OutputKind.Jpeg,size,93),file);
        }
        using var source=File.OpenRead(path);
        var d=Store.Import(source,"Reference.jpg",path,false);
        double u=width/4000d;
        var r=Recipe.Original with{Adjust=new(12,7,-11,5,8),Filter=new(Preset.Cool,34)};
        var text=Mark.New(MarkKind.Text,new(2100*u,550*u),2300*u,420*u,0xffffff,2) with
            {Text="Morning light  2026\nضوء الصباح  ٢٠٢٦",FontSize=128*u,Alignment=Justify.Center,Bold=true};
        r=r.Upsert(text with{Height=TextRasterizer.Measure(text)});
        for(int n=0;n<10;n++)
        {
            var mark=Mark.New(MarkKind.Pen,new(2000*u,(1300+105*n)*u),3000*u,135*u,0xffcb65,10*u) with{
                Opacity=78,Points=Enumerable.Range(0,151).Select(i=>new Vec(u*(i*20-1500),u*65*Math.Sin(i*.2+n))).ToImmutableArray()};
            r=r.Upsert(mark);
        }
        r=r.Upsert(Mark.New(MarkKind.Rectangle,new(3100*u,2360*u),920*u,450*u,0x91dfd2,24*u))
            .Upsert(Mark.New(MarkKind.Ellipse,new(910*u,1900*u),650*u,880*u,0xfefefe,19*u) with{Opacity=68,Fill=true});
        var m=d.Document.Update(r,1);
        var sample=FileAt("Reference.imedproj");
        Publish.Save(Destination.Prepare(sample,false,Loc),d,m,Fonts,default);
        Store.Delete(d.Key);
        return sample;
    }
    static Task<long> Frame(MainWindow w)
    {
        var t=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        w.RequestAnimationFrame(_=>t.TrySetResult(Stopwatch.GetTimestamp()));
        return t.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
    sealed class DrawStamp { public long Value; }
    // Observe actual drawing of a new bitmap, followed by the next render-loop callback.
    // The latter is a presentation proxy. It is not an external measurement of monitor scanout.
    static async Task<long> Drawn(MainWindow w,CanvasView canvas,int edge,string stage="preview",DrawStamp? onDraw=null)
    {
        long after=canvas.ImageSequence, drawn=0;
        PixelSize last=default;
        bool submitted=false;
        var t=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Draw(PixelSize size,long stamp)
        {
            drawn=stamp;last=size;
            if(stamp<=after||Math.Max(size.Width,size.Height)!=edge)return;
            submitted=true;
            if(onDraw!=null)onDraw.Value=Stopwatch.GetTimestamp();
            canvas.FrameDrawn-=Draw;
            w.RequestAnimationFrame(_=>t.TrySetResult(Stopwatch.GetTimestamp()));
        }
        canvas.FrameDrawn+=Draw;
        try{return await t.Task.WaitAsync(TimeSpan.FromSeconds(24));}
        catch(TimeoutException ex)
        {
            // Distinguish an absent decode from a missed drawing or a missing
            // display callback. Never count a timeout as a successful frame.
            string detail=$"{stage}, requested={edge} start={after} current={canvas.ImageSequence} "+
                $"lastDraw={drawn} size={last} submitted={submitted} visible={canvas.IsEffectivelyVisible} "+
                $"bounds={canvas.Bounds.Size} window={w.WindowState} active={w.DataContext is Workspace}";
            throw new TimeoutException("Preview wait failed at "+detail,ex);
        }
        finally{canvas.FrameDrawn-=Draw;}
    }
    static double Elapsed(long start,long end)=>Math.Round(Stopwatch.GetElapsedTime(start,end).TotalMilliseconds,3);
    static double P95(List<double> values)=>values.Order().ElementAt((int)Math.Ceiling(.95*values.Count)-1);
    static async Task Measure(MainWindow window,bool large,bool software,bool panOnly,bool profile,int repetitions)
    {
        Store=new(Loc,Fonts);
        using var host=Process.GetCurrentProcess();
        double Mb(long value)=>Math.Round((double)value/Rules.MiB,2);
        double Cpu()=>host.TotalProcessorTime.TotalSeconds;
        double Peak(){host.Refresh();return Mb(host.PeakWorkingSet64);}
        double Resident(){host.Refresh();return Mb(host.WorkingSet64);}
        void Report(string name)
        {
            if(!profile||!OperatingSystem.IsLinux())return;
            var parts=File.ReadLines("/proc/self/status").Where(x=>x.StartsWith("Rss")||x.StartsWith("Threads:"))
                .Select(x=>x.Replace("\t"," ").Replace(" kB",""));
            Console.WriteLine($"PROFILE {name} managedMiB={Mb(GC.GetTotalMemory(false))} {string.Join(' ',parts)}");
        }
        int cpus=Environment.ProcessorCount;
        var canvas=window.FindControl<CanvasView>("Picture")!;
        Console.WriteLine($"BENCH {RuntimeInformation.OSDescription} processors={cpus} runtime={Environment.Version} software={software} displayScale={window.RenderScaling} longEdge={(large?8000:4000)}");
        var backend=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rendered=new ConcurrentQueue<double>();
        var stamps=new ConcurrentQueue<long>();
        var idleIntervals=new List<double>();
        long pendingStamp=0;
        canvas.RenderProbe+=c=>{
            long start=pendingStamp;
            if(start==0&&backend.Task.IsCompleted)return;
            pendingStamp=0;
            c.Custom(new SamplePresentation(new Rect(canvas.Bounds.Size),ctx=>{
                if(start!=0)
                {
                    long now=Stopwatch.GetTimestamp();
                    stamps.Enqueue(now);rendered.Enqueue(Elapsed(start,now));
                }
                if(backend.Task.IsCompleted)return;
                var feature=ctx.TryGetFeature<ISkiaSharpApiLeaseFeature>();
                if(feature==null){backend.TrySetResult("unknown");return;}
                using var lease=feature.Lease();
                backend.TrySetResult(lease.GrContext==null?"Skia CPU":"Skia GPU");
            }));
        };
        if(!large&&!panOnly)
        {
            await Task.Delay(1200);
            double startCpu=Cpu();var idle=Stopwatch.StartNew();var startMem=Resident();
            if(profile)Report("startup");
            await Task.Delay(profile?1000:60000);
            double cpu=(Cpu()-startCpu)*100d/cpus/idle.Elapsed.TotalSeconds;
            Console.WriteLine($"IDLE seconds={idle.Elapsed.TotalSeconds:F2} startMiB={startMem} endMiB={Resident()} cpuPercent={cpu:F4}");
        }
        var file=MakeReference(large?8000:4000);
        long retained=0;
        window.SourceRetained+=()=>retained=Stopwatch.GetTimestamp();
        var first=new List<double>();var working=new List<double>();var final=new List<double>();var jpeg=new List<double>();
        var memory=new List<double>();
        var frameTime=new List<double>();var drawTime=new List<double>();
        int times=large||panOnly?1:20;
        for(int i=0;i<times;i++)
        {
            var shown=Drawn(window,canvas,1024);
            var settled=Drawn(window,canvas,2048);
            await window.OpenPaths([file]);
            first.Add(Elapsed(retained,await shown));
            await settled;
            if(i!=times-1)
            {
                var active=(Workspace)window.DataContext!;
                await window.CloseDocument();
                Store.Delete(active.Draft.Key);
                memory.Add(Resident());
                if(i is 0 or 10 or 18)Report("close"+(i+1));
            }
        }
        Console.WriteLine($"BACKEND {await backend.Task.WaitAsync(TimeSpan.FromSeconds(10))}");
        Console.WriteLine($"OPEN firstPreviewP95={P95(first)} closeRSSMiB={string.Join(',',memory)}");
        var doc=(Workspace)window.DataContext!;
        if(!large)
        {
            var init=Drawn(window,canvas,2048);
            await window.Switch(Tool.Adjust);await init;
            var slider=window.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<Slider>().First();
            // A diagnostic run keeps the submission point and the following
            // callback separate. Never replace the ordinary input-to-callback metric.
            List<object>? stages=profile?new():null;
            for(int i=0;i<(panOnly?2:20);i++)
            {
                var initial=profile?new DrawStamp():null;
                var settled=profile?new DrawStamp():null;
                var next=Drawn(window,canvas,1024,onDraw:initial);
                var settle=Drawn(window,canvas,2048,onDraw:settled);
                long start=Stopwatch.GetTimestamp();
                slider.Value=i%2==0?18:22;
                long changed=profile?Stopwatch.GetTimestamp():0;
                long smallFrame=await next;
                working.Add(Elapsed(start,smallFrame));
                long largeFrame=await settle;
                final.Add(Elapsed(start,largeFrame));
                if(stages!=null)
                {
                    long smallDraw=initial!.Value,largeDraw=settled!.Value;
                    Rules.Require(start<=changed&&changed<=smallDraw&&smallDraw<=smallFrame&&
                        smallDraw<=largeDraw&&largeDraw<=largeFrame,"Unexpected preview event order");
                    stages.Add(new {
                        setter=Elapsed(start,changed),
                        draw=Elapsed(start,smallDraw),callback=Elapsed(start,smallFrame),
                        settledDraw=Elapsed(start,largeDraw),settledCallback=Elapsed(start,largeFrame)
                    });
                }
                await Task.Delay(25);
            }
            if(stages!=null)Console.WriteLine("PREVIEW-STAGES "+JsonSerializer.Serialize(stages));
            var reset=Drawn(window,canvas,2048);
            window.ResolveSession(false);await reset;
            Console.WriteLine($"PREVIEW interactiveP95={P95(working)} settledP95={P95(final)}");
            // Same window, photo and callback chain with no pan or zoom. This measures
            // scheduler cadence independently of the amount of drawing done by the app.
            var control=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            long previous=0;int controlCount=0;
            void Baseline(TimeSpan _)
            {
                long tick=Stopwatch.GetTimestamp();
                if(controlCount>10)idleIntervals.Add(Elapsed(previous,tick));
                previous=tick;
                if(++controlCount>251){control.TrySetResult(true);return;}
                window.RequestAnimationFrame(Baseline);
            }
            window.RequestAnimationFrame(Baseline);
            await control.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Console.WriteLine($"CADENCE count={idleIntervals.Count} intervalP95={P95(idleIntervals)} percentWithin16.7={100d*idleIntervals.Count(x=>x<=16.7)/idleIntervals.Count:F2}");
            var end=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            long before=0,pan=0;int count=0;
            void Draw(PixelSize _,long __)
            {
                if(pan!=0&&count>10)drawTime.Add(Elapsed(pan,Stopwatch.GetTimestamp()));
                pan=0;
            }
            void Animate(TimeSpan _)
            {
                long tick=Stopwatch.GetTimestamp();
                if(count>10)frameTime.Add(Elapsed(before,tick));
                before=tick;
                if(++count>251){end.TrySetResult(true);return;}
                pan=tick;pendingStamp=count>10?tick:0;
                canvas.Zoom(count%2==0?1.005:1/1.005);
                canvas.Pan(new(count%2==0?2:-2,1));
                window.RequestAnimationFrame(Animate);
            }
            canvas.FrameDrawn+=Draw;
            window.RequestAnimationFrame(Animate);
            await end.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await Task.Delay(150);
            canvas.FrameDrawn-=Draw;canvas.Fit();
            var latency=rendered.ToList();
            if(latency.Count>0)Console.WriteLine($"COMPOSITOR frames={latency.Count} latencyP95={P95(latency)} percentWithin16.7={100d*latency.Count(x=>x<=16.7)/latency.Count:F2}");
            Console.WriteLine($"PAN submitted={drawTime.Count} drawP95={P95(drawTime)} intervalP95={P95(frameTime)} percentWithin16.7={100d*frameTime.Count(x=>x<=16.7)/frameTime.Count:F2}");
        }
        if(panOnly)
        {
            Console.WriteLine($"MEM peakMiB={Peak()}");
            var presented=stamps.ToArray();
            Console.WriteLine("PAN-SAMPLES "+JsonSerializer.Serialize(new {
                frameTime,drawTime,rendered,idleIntervals,
                renderIntervals=presented.Zip(presented.Skip(1),Elapsed).ToArray()
            }));
            await window.CloseDocument();
            Console.WriteLine("PAN-COMPLETED");
            return;
        }
        Report("after-interaction");
        var recipe=doc.Document.Recipe;
        Rules.Require(recipe.Marks.Length==13&&recipe.Crop==Crop.All&&recipe.Adjust!=default,"Unexpected fixture");
        var output=new OutputOptions(OutputKind.Jpeg,doc.Source,90);
        double begin=Resident();
        try
        {
            for(int i=0;i<times;i++)
            {
                var target=FileAt("photo"+i+".jpg");
                long start=Stopwatch.GetTimestamp();
                var receipt=await window.RenderOutput(Destination.Prepare(target,false,Loc),doc.Draft,doc.Document,output);
                jpeg.Add(Elapsed(start,Stopwatch.GetTimestamp()));
                if(receipt.Status!=Stage.Succeeded||receipt.Bytes==0)throw new IOException("No output");
                File.Delete(target);
                if(i is 0 or 10 or 19)Report("export"+(i+1));
            }
            Console.WriteLine($"JPEG quality=90 outputs={jpeg.Count} exportP95={P95(jpeg)} beginMiB={begin} endMiB={Resident()} peakMiB={Peak()}");
        }
        catch(InsufficientMemoryException) when(large){Console.WriteLine($"48MP REFUSED BY PLANNER peakMiB={Peak()}");}
        if(!large)
        {
            var png=new OutputOptions(OutputKind.Png,doc.Source);
            var start=Stopwatch.GetTimestamp();
            var result=await window.RenderOutput(Destination.Prepare(FileAt("photo.png"),false,Loc),doc.Draft,doc.Document,png);
            Console.WriteLine($"PNG milliseconds={Elapsed(start,Stopwatch.GetTimestamp())} peakMiB={Peak()} bytes={result.Bytes}");
        }
        var cycles=new List<double>();
        if(!large&&!profile)
        {
            // Separate from the uncropped timing set. Crop through the text object and
            // render only the native crop, then exercise a complete workflow on each reopen.
            var crop=new Box(1000,450,2000,1500);
            var cropped=recipe with{Crop=Crop.From(crop,doc.Source)};
            var snapshot=doc.Document.Update(cropped,doc.Document.Revision+1);
            var target=FileAt("native-crop.jpg");
            long beginCrop=Stopwatch.GetTimestamp();
            var receipt=await window.RenderOutput(Destination.Prepare(target,false,Loc),doc.Draft,snapshot,
                new OutputOptions(OutputKind.Jpeg,crop.Size,90));
            double elapsed=Elapsed(beginCrop,Stopwatch.GetTimestamp());
            Rules.Require(receipt.Status==Stage.Succeeded&&ImageSource.Inspect(target,"crop.jpg","test").Raw==crop.Size&&
                doc.History.Current==recipe&&cropped.Marks==recipe.Marks,"Unexpected crop or source change");
            Console.WriteLine($"CROP native={crop.W}x{crop.H} milliseconds={elapsed} peakMiB={Peak()}");
        }
        await window.CloseDocument();
        Store.Delete(doc.Draft.Key);
        if(!large&&!profile)
        {
            var owner=(Renderer)typeof(MainWindow).GetField("renderer",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
            var sourceHash=Storage.HashFile(file);
            var observed=repetitions>10?new List<WeakReference<Workspace>>():null;
            var controls=repetitions>50?new List<WeakReference<Slider>>():null;
            var cards=repetitions>50?new List<WeakReference<Control>>():null;
            // Additional diagnostics leave the normal ten-cycle benchmark unchanged.
            // Observe natural collections without forcing the runtime to free memory.
            for(int i=0;i<repetitions;i++)
            {
                var shown=Drawn(window,canvas,2048,$"cycle {i+1} open");
                await window.OpenPaths([file]);await shown;
                var edit=(Workspace)window.DataContext!;
                await window.Switch(Tool.Adjust);
                var slider=window.FindControl<StackPanel>("Options")!.GetVisualDescendants().OfType<Slider>().First();
                // Repeat the same set of 50 valid brightness values in each block.
                int brightness=26+i%50;
                slider.Value=brightness;
                var next=Drawn(window,canvas,2048,$"cycle {i+1} apply");
                window.ResolveSession(true);await next;
                Rules.Require(edit.Modified&&edit.History.Count==1&&edit.History.Current.Marks.Length==13&&
                    edit.History.Current.Adjust.Brightness==brightness&&await edit.Flush(),"Edit or recovery failed during cycle");
                var path=FileAt("cycle.jpg");
                var receipt=await window.RenderOutput(Destination.Prepare(path,false,Loc),edit.Draft,edit.Document,output);
                Rules.Require(receipt.Status==Stage.Succeeded&&edit.Modified&&edit.History.Undo(),"Export cleared state or history");
                edit.Committed();
                Rules.Require(!edit.Modified&&edit.History.Current.Marks.Length==13&&await edit.Flush(),"Undo did not restore the saved recipe");
                await window.CloseDocument();
                Rules.Require(window.DataContext==null&&owner.CachedBytes==0,"Retained decode after close");
                Store.Delete(edit.Draft.Key);
                File.Delete(path);
                cycles.Add(Resident());
                if(observed!=null)
                {
                    observed.Add(new WeakReference<Workspace>(edit));
                    int alive=observed.Count(w=>w.TryGetTarget(out _));
                    int handles=OperatingSystem.IsWindows()?host.HandleCount:Directory.GetFiles("/proc/self/fd").Length;
                    string details="";
                    if(controls!=null)
                    {
                        controls.Add(new WeakReference<Slider>(slider));
                        var items=window.FindControl<StackPanel>("DraftItems")!;
                        if(items.Children.Count>0)cards!.Add(ObserveControl(items));
                        var lastGc=GC.GetGCMemoryInfo();
                        long nonFragmented=lastGc.HeapSizeBytes-lastGc.FragmentedBytes;
                        int sliders=controls.Count(w=>w.TryGetTarget(out _));
                        int homeCards=cards!.Count(w=>w.TryGetTarget(out _));
                        details=$" cards={homeCards} privateMiB={Mb(host.PrivateMemorySize64)} managedAtLastGcMiB={Mb(nonFragmented)} sliders={sliders}";
                        if(OperatingSystem.IsWindows())
                            details+=$" gdi={GetGuiResources(host.Handle,0)} user={GetGuiResources(host.Handle,1)}";
                    }
                    if(repetitions==500&&(i==0||(i+1)%10==0))MeasureAllocations(i+1);
                    Console.WriteLine($"REPEAT-USE cycle={i+1} closeMiB={cycles[^1]} peakMiB={Peak()} managedMiB={Mb(GC.GetTotalMemory(false))} "+
                        $"gen0={GC.CollectionCount(0)} gen1={GC.CollectionCount(1)} gen2={GC.CollectionCount(2)} reachable={alive} handles={handles} cachedBytes={owner.CachedBytes}{details}");
                }
            }
            Rules.Require(Storage.HashFile(file)==sourceHash,"Source project changed during repeated use");
            Console.WriteLine($"CYCLES count={cycles.Count} firstCloseMiB={cycles[0]} lastCloseMiB={cycles[^1]} peakMiB={Peak()} cachedPixelsAfterClose=0");
        }
        long[] submitted=stamps.ToArray();
        double[] renderIntervals=submitted.Zip(submitted.Skip(1),Elapsed).ToArray();
        Console.WriteLine("SAMPLES "+JsonSerializer.Serialize(new{first,working,final,jpeg,frameTime,drawTime,rendered,memory,cycles,idleIntervals,renderIntervals}));
        Console.WriteLine("COMPLETED");
    }
}
