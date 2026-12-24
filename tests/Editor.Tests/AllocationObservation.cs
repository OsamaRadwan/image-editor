using System.Runtime.InteropServices;
using System.Xml.Linq;

// Optional Linux-only diagnostics in the benchmark process. No changes to
// the allocator, garbage collection policy or release application.
internal static partial class Program
{
    [DllImport("libc", EntryPoint="fopen", CharSet=CharSet.Ansi)]
    static extern nint OpenAllocationReport(string path, string mode);

    [DllImport("libc", EntryPoint="malloc_info")]
    static extern int WriteAllocationReport(int options, nint stream);

    [DllImport("libc", EntryPoint="fclose")]
    static extern int CloseAllocationReport(nint stream);

    static void MeasureAllocations(int cycle)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException("Requires Linux with glibc.");
        string path=FileAt($"allocator-{Guid.NewGuid():N}.xml");
        nint stream=OpenAllocationReport(path, "wx");
        if (stream==0) throw new IOException("Cannot create private allocator report");
        try
        {
            int status,close;
            try { status=WriteAllocationReport(0,stream); }
            finally { close=CloseAllocationReport(stream); }
            if (status!=0||close!=0||new FileInfo(path).Length>4*1024*1024)
                throw new IOException("Cannot read allocator counters");
            var memory=GC.GetGCMemoryInfo();
            var proc=File.ReadLines("/proc/self/status")
                .Select(line=>line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
                .Where(fields=>fields[0] is "RssAnon:" or "RssFile:" or "RssShmem:" or "Threads:")
                .ToDictionary(fields=>fields[0],fields=>long.Parse(fields[1],System.Globalization.CultureInfo.InvariantCulture));
            var root=XElement.Load(path);
            // The direct children are process totals. Individual heaps also
            // contain subtotals and must not be added to the totals again.
            long Bytes(string element,string kind)=>(long)root.Elements(element)
                .Single(x=>(string?)x.Attribute("type")==kind).Attribute("size")!;
            long current=Bytes("system","current");
            long free=Bytes("total","fast")+Bytes("total","rest");
            long mapped=Bytes("total","mmap");
            if (free<0||current<free||mapped<0||!root.Elements("heap").Any())
                throw new InvalidDataException("Invalid allocator totals");
            Console.WriteLine($"ALLOCATIONS cycle={cycle} heaps={root.Elements("heap").Count()} arenaBytes={current} "+
                $"freeBytes={free} mappedBytes={mapped} gcCommittedBytes={memory.TotalCommittedBytes} "+
                $"anonymousKiB={proc["RssAnon:"]} fileKiB={proc["RssFile:"]} sharedKiB={proc["RssShmem:"]} threads={proc["Threads:"]}");
        }
        finally { File.Delete(path); }
    }
}
