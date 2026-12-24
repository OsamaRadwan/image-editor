using System.Runtime.InteropServices;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Editor.Core;

namespace Editor.Desktop;

public sealed partial class MainWindow
{
    // Only inspect the type here. Destination.Prepare still verifies ownership,
    // aliases, existing files and the current document at publication time.
    [StructLayout(LayoutKind.Explicit,Size=256)]
    struct LinuxPathStat { [FieldOffset(24)] public uint Mode; }
    [DllImport("libc",EntryPoint="stat",SetLastError=true)]
    static extern int StatPath(string path,out LinuxPathStat info);

    static bool RegularFile(string path)
    {
        if(OperatingSystem.IsLinux()&&RuntimeInformation.ProcessArchitecture==Architecture.X64)
            return StatPath(path,out var stat)==0&&(stat.Mode&0xf000)==0x8000;
        return File.Exists(path);
    }

    static bool WindowsFileName(string path)
    {
        // Accept drive paths only. A pasted device name, network share or
        // alternate data stream must not turn into a different destination.
        if(path.Length<3||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2] is not ('/' or '\\'))return false;
        foreach(var part in path[3..].Split(['/','\\'],StringSplitOptions.RemoveEmptyEntries))
        {
            if(part is "." or "..")continue;
            if(part.EndsWith(' ')||part.EndsWith('.')||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return false;
            var stem=part.Split('.',2)[0].TrimEnd().ToUpperInvariant();
            if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
                stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
                "0123456789¹²³".Contains(stem[3]))return false;
        }
        return true;
    }

    internal static (string? Path,string? Problem) CheckEnteredPath(string input,string? extension)
    {
        try
        {
            // Keep unquoted whitespace intact. It can be part of a Linux filename.
            string path=input;
            if(path.Length>=2&&path[0]=='"'&&path[^1]=='"')path=path[1..^1];
            if(path.Length is 0 or >32767||path.Any(char.IsControl)||!Path.IsPathFullyQualified(path)||
               Path.EndsInDirectorySeparator(path)||string.IsNullOrWhiteSpace(Path.GetFileName(path))||
               Path.GetFileName(path) is "." or ".."||
               (OperatingSystem.IsWindows()&&!WindowsFileName(path)))
                return (null,S.PathRequired);
            path=Path.GetFullPath(path);
            if(extension==null)return RegularFile(path)?(path,null):(null,S.PathMissing);
            if(!Path.HasExtension(path))path+=extension;
            if(!Path.GetExtension(path).Equals(extension,StringComparison.OrdinalIgnoreCase)&&
               !(extension==".jpg"&&Path.GetExtension(path).Equals(".jpeg",StringComparison.OrdinalIgnoreCase)))
                return (null,S.Extension);
            if(!Directory.Exists(Path.GetDirectoryName(path)))return (null,S.ErrorFolder);
            if(Directory.Exists(path)||File.Exists(path)&&!RegularFile(path))return (null,S.ErrorRegularOutput);
            return (path,null);
        }
        catch(Exception e) when(e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {return (null,S.PathRequired);}
    }

    async Task<(string? Path,bool Browse)> EnterPath(Window owner,string title,string? name,string? extension,bool canBrowse)
    {
        string suggestion="";
        if(name!=null&&extension!=null)
        {
            var folder=Path.GetDirectoryName(Doc.FilePath??Doc.Draft.Original);
            if(string.IsNullOrEmpty(folder))folder=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if(string.IsNullOrEmpty(folder))folder=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            suggestion=Path.Combine(folder,name+extension);
        }
        var entry=new TextBox{Text=suggestion,FlowDirection=FlowDirection.LeftToRight};
        AutomationProperties.SetName(entry,S.FilePath);
        var warning=Label("");
        warning.IsVisible=false;
        entry.TextChanged+=(_,_)=>{
            if(!warning.IsVisible)return;
            warning.IsVisible=false;
            AutomationProperties.SetHelpText(entry,null);
        };
        var fields=Stack(Field(S.FilePath,entry),warning);
        string? chosen=null;
        void Focus()
        {
            if(!entry.IsAttachedToVisualTree())return;
            entry.Focus();
            if(suggestion.Length!=0)
            {
                entry.SelectionStart=suggestion.Length-Path.GetFileName(suggestion).Length;
                entry.SelectionEnd=suggestion.Length-extension!.Length;
            }
            entry.BringIntoView();
        }
        async Task<bool> Check(Window dialog)
        {
            var value=entry.Text??"";
            entry.IsReadOnly=true;
            try
            {
                var result=await Task.Run(()=>CheckEnteredPath(value,extension));
                if(result.Path!=null){chosen=result.Path;return true;}
                warning.Text=result.Problem;warning.IsVisible=true;
                AutomationProperties.SetName(warning,result.Problem);
                AutomationProperties.SetHelpText(entry,result.Problem);
                entry.Focus();entry.BringIntoView();
                return false;
            }
            finally{entry.IsReadOnly=false;}
        }
        string[] buttons=canBrowse?[S.UsePath,S.BrowsePath,S.Cancel]:[S.UsePath,S.Cancel];
        int answer=await OwnedDialog(owner,title,extension==null?S.EnterPath:string.Format(S.OutputPath,extension),
            fields,Check,()=>Dispatcher.UIThread.Post(Focus,DispatcherPriority.Input),buttons);
        return (answer==0?chosen:null,canBrowse&&answer==1);
    }
}
