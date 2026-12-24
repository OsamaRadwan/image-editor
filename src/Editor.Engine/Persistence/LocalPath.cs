using Editor.Core;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static Editor.Core.Rules;

namespace Editor.Persistence;

// Resolve the existing part of a name even if the final component has not been created.
// On Windows this also expands junctions, volume aliases and short (8.3) directory names.
public static class LocalPath
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint sharing,IntPtr security,
        uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder result,uint size,uint flags);
    [DllImport("libc",SetLastError=true)] static extern IntPtr realpath(string path,IntPtr resolved);
    [DllImport("libc")] static extern void free(IntPtr address);
    [DllImport("libc",SetLastError=true)] static extern int open(string name,int flags);
    [DllImport("libc",SetLastError=true)] static extern int fsync(int fd);
    [DllImport("libc")] static extern int close(int fd);

    static IOException Unresolved()=>new(S.ErrorFolder);
    static string ResolveExisting(string path)
    {
        if(OperatingSystem.IsWindows())
        {
            string extended=path.StartsWith(@"\\?\",StringComparison.Ordinal)?path:
                path.StartsWith(@"\\",StringComparison.Ordinal)?@"\\?\UNC\"+path[2..]:@"\\?\"+path;
            using var handle=CreateFileW(extended,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero);
            if(handle.IsInvalid)throw Unresolved();
            var buffer=new StringBuilder(512);
            uint size=GetFinalPathNameByHandleW(handle,buffer,(uint)buffer.Capacity,0);
            if(size>=buffer.Capacity)
            {
                buffer.EnsureCapacity(checked((int)size+1));
                size=GetFinalPathNameByHandleW(handle,buffer,(uint)buffer.Capacity,0);
            }
            if(size==0||size>=buffer.Capacity)throw Unresolved();
            string value=buffer.ToString();
            if(value.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+value[8..];
            if(value.StartsWith(@"\\?\",StringComparison.Ordinal)&&value.Length>=7&&value[5]==':')return value[4..];
            return value;
        }
        if(OperatingSystem.IsLinux())
        {
            var ptr=realpath(path,IntPtr.Zero);
            if(ptr==IntPtr.Zero)throw Unresolved();
            try{return Marshal.PtrToStringUTF8(ptr)??throw Unresolved();}
            finally{free(ptr);}
        }
        throw Unresolved();
    }

    public static string Resolve(string name)
    {
        string path=Path.GetFullPath(name);
        var tail=new Stack<string>();
        while(!Directory.Exists(path)&&!File.Exists(path))
        {
            if(new FileInfo(path).LinkTarget!=null)throw Unresolved();
            tail.Push(Path.GetFileName(path));
            path=Path.GetDirectoryName(path)??throw Unresolved();
        }
        path=ResolveExisting(path);
        while(tail.TryPop(out var part))path=Path.Combine(path,part);
        return path;
    }
    public static string Output(string path,Locations locations)
    {
        path=Path.GetFullPath(path);
        string leaf=Path.GetFileName(path);
        Require(!string.IsNullOrWhiteSpace(leaf)&&(!OperatingSystem.IsWindows()||
            (!leaf.Contains(':')&&leaf==leaf.TrimEnd('.',' ')&&!path.StartsWith(@"\\.\",StringComparison.Ordinal))),
            S.ErrorFilename);
        Require(new FileInfo(path).LinkTarget==null&&!Directory.Exists(path),S.ErrorRegularOutput);
        var parent=Path.GetDirectoryName(path);
        if(parent==null||!Directory.Exists(parent)) throw Unresolved();
        string result=Path.Combine(ResolveExisting(parent),leaf);
        if(File.Exists(result))
        {
            var flags=File.GetAttributes(result);
            Require((flags&(FileAttributes.ReparsePoint|FileAttributes.Directory|FileAttributes.ReadOnly|FileAttributes.Device))==0,
                S.ErrorWritable);
            result=ResolveExisting(result);
        }
        foreach(string folder in new[]{locations.Data,locations.State,locations.Settings,locations.Cache})
        {
            string relative=Path.GetRelativePath(Resolve(folder),result);
            Require(relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)||Path.IsPathRooted(relative),
                S.ErrorPrivateFolder);
        }
        return result;
    }
    // On Linux the directory entry also needs to reach stable storage after a rename.
    public static void FlushParent(string path)
    {
        if(!OperatingSystem.IsLinux())return;
        int fd=open(Path.GetDirectoryName(path)!,0x10000|0x80000); // O_DIRECTORY | O_CLOEXEC
        if(fd<0)throw new IOException(S.ErrorSavedFolder);
        try
        {
            if(fsync(fd)!=0)throw new IOException(S.ErrorDrive);
        }
        finally {close(fd);}
    }
}
