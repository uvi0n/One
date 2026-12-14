using System.IO;
using System.IO.Compression;
using DynamicIsland.Services;
using Xunit;

namespace DynamicIsland.Tests;

public sealed class BlinkSelectionTests
{
    [Fact]
    public async Task FolderAndFilesPreserveNestedNamesAndDoNotDuplicateExplicitDescendants()
    {
        using var temp = Temp.Create();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Root, "Папка")).FullName;
        var sub = Directory.CreateDirectory(Path.Combine(folder, "вложенная")).FullName;
        Directory.CreateDirectory(Path.Combine(folder, "пустая"));
        var nested = Path.Combine(sub, "пример.txt");
        var loose = Path.Combine(temp.Root, "снаружи.txt");
        await File.WriteAllTextAsync(nested, "nested");
        await File.WriteAllTextAsync(loose, "loose");
        var plan = BlinkSelection.Scan([folder, nested, loose], CancellationToken.None);
        Assert.True(plan.Archive);
        Assert.Equal(2, plan.RootCount);
        Assert.Equal(2, plan.FileCount);
        var output = Path.Combine(temp.Root, "output.zip");
        await plan.WriteArchiveAsync(output, CancellationToken.None);
        using var zip = ZipFile.OpenRead(output);
        Assert.NotNull(zip.GetEntry("Папка/пустая/"));
        using var stream = zip.GetEntry("Папка/вложенная/пример.txt")!.Open();
        using var reader = new StreamReader(stream);
        Assert.Equal("nested", await reader.ReadToEndAsync());
        Assert.NotNull(zip.GetEntry("снаружи.txt"));
        Assert.Null(zip.GetEntry("пример.txt"));
        Assert.Equal(2, zip.Entries.Count(x => !x.FullName.EndsWith('/')));
    }

    [Fact]
    public async Task MoreThan128FilesAreActuallyArchived()
    {
        using var temp = Temp.Create();
        var files = Enumerable.Range(0, 150).Select(i => Path.Combine(temp.Root, $"{i:D3}.txt")).ToArray();
        foreach (var f in files) File.WriteAllText(f, f[^7..]);
        var plan = BlinkSelection.Scan(files, CancellationToken.None);
        Assert.True(plan.Archive);
        Assert.Equal(150, plan.FileCount);
        var output = Path.Combine(temp.Root, "output.zip");
        await plan.WriteArchiveAsync(output, CancellationToken.None);
        using var zip = ZipFile.OpenRead(output);
        Assert.Equal(150, zip.Entries.Count);
        Assert.NotNull(zip.GetEntry("149.txt"));
    }

    [Fact]
    public void OneFileRemainsDirectAndPathsAreDeduplicated()
    {
        using var temp = Temp.Create();
        var f = Path.Combine(temp.Root, "normal.bin");
        File.WriteAllBytes(f, [1, 2, 3]);
        var plan = BlinkSelection.Scan([f, f], CancellationToken.None);
        Assert.False(plan.Archive);
        Assert.Equal([f], plan.DirectFiles!);
        Assert.Equal(3, plan.Bytes);
    }

    [Fact]
    public void RejectsCancellationAndMissingSourcesBeforeSharing()
    {
        using var temp = Temp.Create();
        var f = Path.Combine(temp.Root, "not-existing.bin");
        Assert.ThrowsAny<IOException>(() => BlinkSelection.Scan([f], CancellationToken.None));
        Assert.ThrowsAny<OperationCanceledException>(() => BlinkSelection.Scan([temp.Root], new CancellationToken(true)));
    }

    [Fact]
    public async Task RejectsFilesChangedBetweenConsentAndArchiving()
    {
        using var temp = Temp.Create();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Root, "folder")).FullName;
        var f = Path.Combine(folder, "file.txt");
        File.WriteAllText(f, "before");
        var plan = BlinkSelection.Scan([folder], CancellationToken.None);
        File.WriteAllText(f, "after: changed length");
        await Assert.ThrowsAnyAsync<IOException>(() => plan.WriteArchiveAsync(Path.Combine(temp.Root, "output.zip"), CancellationToken.None));
    }

    [Fact]
    public void RejectsDirectoryJunctionWithoutTraversingOutsideSelection()
    {
        using var temp = Temp.Create();
        var source = Directory.CreateDirectory(Path.Combine(temp.Root, "inside")).FullName;
        var outside = Directory.CreateDirectory(Path.Combine(temp.Root, "outside")).FullName;
        // Creating symbolic links requires Windows Developer Mode or an elevated test runner.
        var link = Path.Combine(source, "alias");
        try { Directory.CreateSymbolicLink(link, outside); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException) { return; }
        try { Assert.ThrowsAny<IOException>(() => BlinkSelection.Scan([source], CancellationToken.None)); }
        finally { Directory.Delete(link); }
    }

    private sealed class Temp(string root) : IDisposable
    {
        internal string Root { get; } = root;
        internal static Temp Create() => new(Directory.CreateTempSubdirectory("one-blink-folder-test-").FullName);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
