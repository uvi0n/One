using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DynamicIsland.Services;

internal sealed record BlinkArchiveEntry(string FilePath, string EntryName, long Length, DateTime WriteUtc, bool IsDirectory);

internal sealed class BlinkSelection
{
    private readonly string[] _roots;
    private readonly IReadOnlyList<BlinkArchiveEntry> _entries;
    internal string[]? DirectFiles { get; }
    internal long Bytes { get; }
    internal int FileCount { get; }
    internal int RootCount => _roots.Length;
    internal bool Archive => DirectFiles == null;

    private BlinkSelection(string[] roots, IReadOnlyList<BlinkArchiveEntry> entries, long bytes, int files, string[]? direct)
    { _roots = roots; _entries = entries; Bytes = bytes; FileCount = files; DirectFiles = direct; }

    internal static BlinkSelection Scan(IReadOnlyList<string> dropped, CancellationToken stop)
    {
        if (dropped.Count == 0) throw new IOException("Empty selection.");
        var selected = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in dropped)
        {
            stop.ThrowIfCancellationRequested();
            var (path, directory) = CheckPath(raw);
            selected.TryAdd(path, directory);
        }

        // If a folder and one of its descendants were both selected, include that tree once.
        var roots = selected.Keys.Where(path =>
        {
            for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
                if (selected.TryGetValue(parent, out var included) && included) return false;
            return true;
        }).ToArray();

        var entries = new List<BlinkArchiveEntry>();
        var archiveRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var work = new Stack<(string Path, string Name)>();
        foreach (var path in roots)
        {
            string original = Path.GetFileName(path);
            string label = original;
            for (int i = 2; !archiveRoots.Add(label); i++)
                label = Path.GetFileNameWithoutExtension(original) + $" ({i})" + Path.GetExtension(original);
            work.Push((path, label));
        }
        long bytes = 0;
        int fileCount = 0;
        while (work.TryPop(out var entry))
        {
            stop.ThrowIfCancellationRequested();
            var (path, folder) = CheckPath(entry.Path);
            if (Encoding.UTF8.GetByteCount(entry.Name) >= ushort.MaxValue) throw new IOException("ZIP entry name too long.");
            if (!folder)
            {
                var info = new FileInfo(path);
                bytes = checked(bytes + info.Length);
                fileCount = checked(fileCount + 1);
                entries.Add(new(path, entry.Name, info.Length, info.LastWriteTimeUtc, false));
                continue;
            }

            // Explicit directory entries preserve empty folders.
            entries.Add(new(path, entry.Name + "/", 0, default, true));
            foreach (string child in Directory.EnumerateFileSystemEntries(path))
            {
                stop.ThrowIfCancellationRequested();
                work.Push((child, entry.Name + "/" + Path.GetFileName(child)));
            }
        }
        var direct = roots.Any(x => selected[x]) ? null : BlinkShare.PrepareFiles(roots);
        return new BlinkSelection(roots, entries, bytes, fileCount, direct);
    }

    private static (string Path, bool IsDirectory) CheckPath(string source)
    {
        if (source.Length < 4 || !(source[0] is >= 'A' and <= 'Z' or >= 'a' and <= 'z') ||
            source[1] != ':' || source[2] != '\\' || source.IndexOf(':', 2) >= 0 ||
            source.Contains('\0') || !Path.IsPathFullyQualified(source))
            throw new IOException("Not an ordinary local path.");
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var root = Path.GetPathRoot(path) ?? throw new IOException("No drive root.");
        if (StringComparer.OrdinalIgnoreCase.Equals(path, root) || new DriveInfo(root).DriveType == DriveType.Network)
            throw new IOException("Drive roots and remote drives are not supported.");
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new IOException("Links and devices are not supported.");
        for (var parent = Path.GetDirectoryName(path); parent != null; parent = Path.GetDirectoryName(parent))
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Links are not supported.");
        return (path, (attributes & FileAttributes.Directory) != 0);
    }

    internal async Task WriteArchiveAsync(string target, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        // Stored ZIP64: require room for payload plus metadata, never buffer the payload in memory.
        var drive = new DriveInfo(Path.GetPathRoot(target)!);
        if (drive.AvailableFreeSpace < checked(Bytes + _entries.Count * 160L + 65_536))
            throw new BlinkDiskSpaceException();
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 131072, FileOptions.Asynchronous);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
        foreach (var item in _entries)
        {
            stop.ThrowIfCancellationRequested();
            var (fullPath, isDirectory) = CheckPath(item.FilePath);
            if (isDirectory != item.IsDirectory) throw new IOException("Selection changed.");
            if (isDirectory)
            {
                zip.CreateEntry(item.EntryName, CompressionLevel.NoCompression);
                continue;
            }
            await using var input = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            // Verify the actual opened handle before copying. A junction or link swapped in after
            // validation must not silently copy material outside the authorized paths.
            EnsureHandleNamesPath(input.SafeFileHandle, fullPath);
            if (input.Length != item.Length || File.GetLastWriteTimeUtc(fullPath) != item.WriteUtc)
                throw new IOException("Selection changed before copying.");
            var entry = zip.CreateEntry(item.EntryName, CompressionLevel.NoCompression);
            if (item.WriteUtc.Year is >= 1980 and <= 2107) entry.LastWriteTime = new DateTimeOffset(item.WriteUtc);
            await using var content = entry.Open();
            await input.CopyToAsync(content, 131072, stop);
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint count, uint flags);

    private static void EnsureHandleNamesPath(SafeFileHandle handle, string expected)
    {
        var buffer = new StringBuilder(512);
        uint size = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        if (size >= buffer.Capacity && size < 32768)
        {
            buffer = new StringBuilder((int)size + 1);
            size = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
        }
        if (size == 0 || size >= buffer.Capacity) throw new IOException("Could not verify local file path.");
        var actual = buffer.ToString();
        if (actual.StartsWith(@"\\?\", StringComparison.Ordinal)) actual = actual[4..];
        if (!StringComparer.OrdinalIgnoreCase.Equals(expected, actual))
            throw new IOException("Opened source no longer matches the original path.");
    }
}

internal sealed class BlinkDiskSpaceException : IOException { }

internal sealed class BlinkArchiveStaging : IDisposable
{
    private readonly string _directory;
    internal string PathToArchive { get; }

    internal BlinkArchiveStaging(string preferredName = "Blink.zip")
    {
        var parent = Path.Combine(OneProfile.Local, "Blink-Staging");
        Directory.CreateDirectory(parent);
        for (string? p = parent; p != null; p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        _directory = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        PathToArchive = Path.Combine(_directory, preferredName);
    }

    public void Dispose()
    {
        // Only our single output file and the now-empty GUID directory, never a recursive removal.
        try
        {
            if ((File.GetAttributes(_directory) & FileAttributes.ReparsePoint) != 0) return;
            File.Delete(PathToArchive);
            Directory.Delete(_directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
