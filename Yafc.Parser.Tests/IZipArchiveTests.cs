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

    private static IZipArchive CreateArchive(ArchiveType type, Stream stream) => type switch {
        ArchiveType.BackslashTolerant => new BackslashTolerantZipArchive(stream),
        ArchiveType.ZipArchiveAdapter => new ZipArchiveAdapter(stream),
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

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
        using IZipArchive archive = CreateArchive(type, BackslashTolerantZipArchiveTests.CreateTestZip());
        Assert.NotNull(archive.GetEntry("mod/info.json"));
    }

    [Theory]
    [MemberData(nameof(Archives))]
    internal void FullName_IsAccessible(ArchiveType type) {
        using IZipArchive archive = CreateArchive(type, BackslashTolerantZipArchiveTests.CreateTestZip());
        IZipEntry entry = archive.GetEntry("mod/info.json")!;
        Assert.Contains("info.json", entry.FullName);
    }
}
