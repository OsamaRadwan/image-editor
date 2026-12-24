using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Editor.Core;
using Editor.Persistence;
using Editor.Rendering;

internal static partial class Program
{
    record JpegMeasurement(string Method,double PixelsMiB,double PeakMiB,double Milliseconds,
        string RasterSha256,string JpegSha256);

    // Separate processes keep generation, UI setup and the other method's high-water
    // mark out of this comparison. Desktop performance is measured by Benchmark.cs.
    static void JpegProfile(bool large)
    {
        string project=MakeReference(large?8000:4000);
        string hash=Storage.HashFile(project);
        JpegMeasurement RunOne(string method)
        {
            var info=new ProcessStartInfo(Environment.ProcessPath!)
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            if(Path.GetFileNameWithoutExtension(Environment.ProcessPath)=="dotnet")
                info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            foreach(string arg in new[]{"--jpeg-measure",method,project})info.ArgumentList.Add(arg);
            using var p=Process.Start(info)??throw new InvalidOperationException("Cannot start measurement");
            var report=p.StandardOutput.ReadToEndAsync();
            if(!p.WaitForExit(150_000))
            {
                p.Kill();p.WaitForExit();
                throw new TimeoutException("JPEG measurement");
            }
            string data=report.GetAwaiter().GetResult();
            Expect(p.ExitCode==0,"JPEG measurement failed "+data);
            string line=data.Split('\n').Single(x=>x.StartsWith("JPEG-SAMPLE ",StringComparison.Ordinal));
            var result=JsonSerializer.Deserialize<JpegMeasurement>(line["JPEG-SAMPLE ".Length..])!;
            Expect(result.Method==method&&result.PeakMiB>0&&result.Milliseconds>0);
            return result;
        }
        for(int i=0;i<4;i++)
        {
            var first=RunOne(i%2==0?"full":"rows");
            var second=RunOne(i%2==0?"rows":"full");
            Expect(first.RasterSha256==second.RasterSha256&&first.JpegSha256==second.JpegSha256);
            Console.WriteLine("JPEG-PAIR "+JsonSerializer.Serialize(new{first,second}));
        }
        Expect(Storage.HashFile(project)==hash);
    }
    static void JpegMeasure(string method,string path)
    {
        Expect(method is "full" or "rows");
        using var file=File.OpenRead(path);
        var draft=Store.Import(file,"Reference.imedproj",path,true);
        var recipe=draft.Document.Recipe;
        var source=draft.Document.Source;
        var size=recipe.Output(source.Upright);
        Expect(size==source.Upright&&size.Longest is 4000 or 8000&&source.Mime=="image/jpeg");
        using var host=Process.GetCurrentProcess();
        var settings=new OutputOptions(OutputKind.Jpeg,size,90);
        var output=FileAt("measured.jpg");
        var timer=Stopwatch.StartNew();
        // At native edges over 2,048 the preview flag selects full decode on a
        // single canvas with the same sampling and color transforms as export.
        using var result=Paint.Render(draft.FileName,source,recipe,size,matte:settings.Background,preview:method=="full");
        long cached=Paint.CachedBytes;
        Expect(cached==(method=="full"?MemoryPlan.Pixels(size):0));
        Paint.ReleaseLarge();
        using(var destination=File.Create(output))Renderer.Encode(result,settings,destination);
        timer.Stop();
        host.Refresh();
        double peak=host.PeakWorkingSet64/1048576d;
        string pixels=Convert.ToHexString(SHA256.HashData(result.GetPixelSpan()));
        var stats=new JpegMeasurement(method,Math.Round(cached/1048576d,2),Math.Round(peak,2),
            Math.Round(timer.Elapsed.TotalMilliseconds,2),pixels,Storage.HashFile(output));
        Console.WriteLine("JPEG-SAMPLE "+JsonSerializer.Serialize(stats));
    }
}
