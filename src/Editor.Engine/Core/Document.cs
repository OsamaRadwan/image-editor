using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Editor.Core;

public enum MarkKind { Text, Pen, Rectangle, Ellipse, Arrow }
public enum Justify { Left, Center, Right }
public enum OutputKind { Png, Jpeg, WebpLossy, WebpLossless }

public sealed record Mark(Guid Id, MarkKind Kind, Vec Center, double Width, double Height,
    uint Rgb, double Stroke, int Opacity, double Angle, bool Mirror,
    bool Fill, string Text, double FontSize, bool Bold, Justify Alignment, ImmutableArray<Vec> Points)
{
    public static Mark New(MarkKind kind, Vec center, double w, double h, uint color, double stroke) =>
        new(Guid.NewGuid(),kind,center,w,h,color,stroke,100,0,false,false,"",48,false,Justify.Left,[]);
    public Vec ToLocal(Vec v)
    {
        var d=(v-Center).Rotate(-Angle);
        return Mirror ? new(-d.X,d.Y) : d;
    }
    public bool Hit(Vec point,double pad)
    {
        var p=ToLocal(point);
        var tolerance=pad+Stroke*.5;
        if(Kind is MarkKind.Pen or MarkKind.Arrow)
        {
            if(Points.Length==1) return (p-Points[0]).Length()<=tolerance;
            for(int i=1;i<Points.Length;i++)
            {
                var v=Points[i]-Points[i-1]; var u=p-Points[i-1];
                double t=Math.Clamp((v.X*u.X+v.Y*u.Y)/Math.Max(.000001,v.X*v.X+v.Y*v.Y),0,1);
                if ((u-v*t).Length()<=tolerance) return true;
            }
            return false;
        }
        return Math.Abs(p.X)<=Width/2+tolerance && Math.Abs(p.Y)<=Height/2+tolerance;
    }
    public Mark Resized(double w, double h)
    {
        w=Math.Max(1,w); h=Math.Max(1,h);
        return this with { Width=w, Height=h, Points=Points.Select(v=>new Vec(v.X*w/Width,v.Y*h/Height)).ToImmutableArray() };
    }
}

public sealed record Recipe(Crop Crop, Pose Pose, Look Filter, Adjustments Adjust, ImmutableArray<Mark> Marks)
{
    public static Recipe Original { get; } = new(Crop.All,default,Look.Neutral,default,[]);
    public SizeI Output(SizeI source) => Pose.Output(Crop.Pixels(source).Size);
    public Recipe Upsert(Mark mark)
    {
        int i=Index(mark.Id);
        return this with { Marks=i<0 ? Marks.Add(mark) : Marks.SetItem(i,mark) };
    }
    public int Index(Guid id)
    {
        for(int i=0;i<Marks.Length;i++) if(Marks[i].Id==id) return i;
        return -1;
    }
    public Recipe Remove(Guid id) => Index(id) is int i && i>=0 ? this with { Marks=Marks.RemoveAt(i) } : this;
    public Recipe Reorder(Guid id,int step)
    {
        int i=Index(id),j=i+step;
        return i<0 || j<0 || j>=Marks.Length ? this : this with { Marks=Marks.RemoveAt(i).Insert(j,Marks[i]) };
    }
}

public sealed record SourceInfo(string Name,string Mime,long Bytes,string Sha256,SizeI Raw,int Exif,SizeI Upright);
public sealed record OutputOptions(OutputKind Kind, SizeI Size, int Quality=90, uint Background=0xffffff)
{
    [JsonIgnore] public string Extension => Kind switch {OutputKind.Png=>".png",OutputKind.Jpeg=>".jpg",_=>".webp"};
    [JsonIgnore] public string Mime => Kind switch {OutputKind.Png=>"image/png",OutputKind.Jpeg=>"image/jpeg",_=>"image/webp"};
}
public sealed record Manifest(int Schema, int Renderer, Guid Id, string Name, DateTimeOffset Created, DateTimeOffset Modified,
    SourceInfo Source, Recipe Recipe, string FontSet, long Revision, long SavedRevision, OutputOptions Export)
{
    public static Manifest Create(SourceInfo source, string fonts)
    {
        var name=Path.GetFileNameWithoutExtension(source.Name);
        if (string.IsNullOrWhiteSpace(name)) name=S.ErrorUntitled;
        return new(1,1,Guid.NewGuid(),name,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,source, Recipe.Original,
            fonts,0,-1,new(OutputKind.Png,source.Upright));
    }
    public Manifest Update(Recipe recipe,long revision) => this with {
        Recipe=recipe, Revision=revision, Modified=DateTimeOffset.UtcNow,
        Export=recipe.Output(Source.Upright)==Recipe.Output(Source.Upright)?Export:Export with{ Size=recipe.Output(Source.Upright) }
    };
}

public static class Rules
{
    public const long MiB=1024*1024;
    public const int MaxPoints=32768,MaxMarks=2048;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General) {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,MaxDepth=32,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false,RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)}
    };
    public static void Require(bool ok,string text)
    {
        if(!ok) throw new InvalidDataException(text);
    }
    public static void CheckSize(SizeI s) => Require(s.W>0&&s.H>0&&s.Longest<=32768&&s.Area<=200_000_000,
        S.ErrorDimensions);
    public static void CheckOutput(OutputOptions opt,SizeI native)
    {
        SizeI s=opt.Size;
        Require(Enum.IsDefined(opt.Kind)&&opt.Quality is >=1 and <=100&&opt.Background<=0xffffff,S.ErrorOutputOptions);
        Require(s.W>0&&s.H>0&&s.W<=native.W&&s.H<=native.H&&(native.ByWidth(s.W)==s||native.ByHeight(s.H)==s),
            S.ErrorProportions);
    }
    public static void Check(Recipe recipe,SizeI size)
    {
        var c=recipe.Crop;
        Require(c.Left>=0&&c.Top>=0&&c.Right<=1&&c.Bottom<=1&&c.Left<c.Right&&c.Top<c.Bottom&&Crop.From(c.Pixels(size),size)==c,
            S.ErrorCrop);
        Require(recipe.Pose.Turns is >=0 and <4&&Enum.IsDefined(recipe.Filter.Id)&&recipe.Filter.Strength is >=0 and <=100
            && recipe.Adjust.Values().All(v=>v is >=-100 and <=100),S.ErrorEditSettings);
        Require(!recipe.Marks.IsDefault&&recipe.Marks.Length<=MaxMarks,S.ErrorMarkCount);
        var ids=new HashSet<Guid>(); long points=0,chars=0,textArea=0;
        bool Valid(Vec v) => Math.Abs(v.X)<=131072 && Math.Abs(v.Y)<=131072;
        foreach(var m in recipe.Marks)
        {
            if(m is null) throw new InvalidDataException(S.ErrorMissingMark);
            Require(m.Id!=Guid.Empty&&ids.Add(m.Id)&&Enum.IsDefined(m.Kind)&&Valid(m.Center)&&m.Width is >=1 and <=65536
                &&m.Height is >=1 and <=65536&&m.Stroke is >=.01 and <=8192&&m.Opacity is >=0 and <=100&&m.Rgb<=0xffffff
                &&Math.Abs(m.Angle)<=3600&&Enum.IsDefined(m.Alignment)&&m.FontSize is >=1 and <=4096
                &&m.Text is {Length:<=8192}&&!m.Points.IsDefault&&m.Points.Length<=MaxPoints&&m.Points.All(Valid),
                S.ErrorMark);
            Require(m.Kind switch {
                MarkKind.Pen=>m.Points.Length>0,MarkKind.Arrow=>m.Points.Length==2,
                MarkKind.Text=>m.Points.Length==0&&m.Text.Length>0,_=>m.Points.Length==0
            },S.ErrorGeometry);
            if(m.Kind==MarkKind.Text)
            {
                long area=checked((long)Math.Ceiling(m.Width)*(long)Math.Ceiling(m.Height));
                Require(area<=64_000_000,S.ErrorTextSize);
                textArea+=area;
            }
            points+=m.Points.Length; chars+=m.Text.Length;
        }
        // Upper bounds for compact UTF-8 including JSON escaping and round-trip doubles.
        Require(textArea<=256_000_000&&chars<=262144&&points*72+chars*6+recipe.Marks.Length*768L < 15*MiB,S.ErrorComplexity);
    }
    public static void Check(Manifest m,string fonts)
    {
        Require(m.Schema==1&&m.Renderer==1,S.ErrorProjectVersion);
        Require(m.Id!=Guid.Empty&&m.Name is {Length:>0 and <=512}&&m.Revision is >=0 and <long.MaxValue
            && m.SavedRevision>=-1 && m.SavedRevision<=m.Revision,S.ErrorProjectId);
        Require(m.FontSet==fonts,S.ErrorFontSet);
        var s=m.Source;
        Require(s.Name is {Length:>0 and <=1024}&&s.Bytes is >0 and <=256*MiB&&s.Sha256 is {Length:64}
            &&s.Sha256.All(char.IsAsciiHexDigit)&&s.Exif is >=1 and <=8
            && s.Mime is "image/jpeg" or "image/png" or "image/bmp" or "image/webp",S.ErrorSourceInfo);
        CheckSize(s.Raw);
        Require(Pose.FromExif(s.Exif).Output(s.Raw)==s.Upright,S.ErrorDirection);
        Check(m.Recipe,s.Upright); CheckOutput(m.Export,m.Recipe.Output(s.Upright));
    }
}
