namespace Yafc.Parser.Tests;

public class IZipArchiveTests {
    public enum ArchiveType {
        BackslashTolerant,
        ZipArchiveAdapter
    }

    public static TheoryData<ArchiveType> Archives => [
        ArchiveType.BackslashTolerant,
        ArchiveType.ZipArchiveAdapter
    ];

    private static IZipArchive CreateArchive(ArchiveType type, Stream stream, bool leaveOpen = false) => type switch {
        ArchiveType.BackslashTolerant => new BackslashTolerantZipArchive(stream, leaveOpen),
        ArchiveType.ZipArchiveAdapter => new ZipArchiveAdapter(stream, leaveOpen),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static MemoryStream TestZip => BackslashTolerantZipArchiveTests.TestZip;

    [Theory]
    [MemberData(nameof(Archives))]
    internal void DuplicateEntryNames_KeepsFirstEntry(ArchiveType type) {
        using IZipArchive archive = CreateArchive(type, BackslashTolerantZipArchiveTests.CreateDuplicateEntriesZip());
        Assert.Equal(2, archive.Entries.Count);
        Assert.Single(archive.Entries, e => e.FullName == "mod/graphics/");
        Assert.Equal("first", BackslashTolerantZipArchiveTests.ReadEntry(archive.GetEntry("mod/info.json")!));
    }

    [Theory]
    [MemberData(nameof(Archives))]
    internal void GetEntry_FindsExistingEntry(ArchiveType type) {
        using IZipArchive archive = CreateArchive(type, TestZip, leaveOpen: true);
        Assert.NotNull(archive.GetEntry("mod/info.json"));
    }

    [Theory]
    [MemberData(nameof(Archives))]
    internal void FullName_IsAccessible(ArchiveType type) {
        using IZipArchive archive = CreateArchive(type, TestZip, leaveOpen: true);
        IZipEntry entry = archive.GetEntry("mod/info.json")!;
        Assert.Contains("info.json", entry.FullName);
    }
}
