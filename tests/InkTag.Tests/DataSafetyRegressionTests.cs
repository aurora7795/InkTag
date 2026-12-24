using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using InkTag.Core;
using InkTag.Core.Backup;
using InkTag.Core.IO;
using InkTag.Core.Renaming;
using InkTag.Mcp;
using ModelContextProtocol.Protocol;
using Xunit;

namespace InkTag.Tests;

/// <summary>
/// Guards against edits, restores and exports destroying data the user did not ask to change.
/// </summary>
[Collection("ProcessStateTests")]
public class DataSafetyRegressionTests : IDisposable
{
    private const string LegacyComment = "{\"ComicBookInfo/1.0\":{\"series\":\"Legacy Series\",\"issue\":\"7\"}}";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "InkTagSafety_" + Guid.NewGuid().ToString("N"));
    private readonly string _comics;
    private readonly MetadataEditor _editor = new();

    public DataSafetyRegressionTests()
    {
        _comics = Path.Combine(_root, "comics");
        Directory.CreateDirectory(_comics);
        MetadataBackupService.SetGlobalCustomBackupDirectory(Path.Combine(_root, "backups"));
        ComicTools.ReadOnlyOverride = null;
        ComicTools.AllowedRootsOverride = new List<string> { _comics };
    }

    public void Dispose()
    {
        ComicTools.AllowedRootsOverride = null;
        MetadataBackupService.SetGlobalCustomBackupDirectory(null);
        try { Directory.Delete(_root, true); } catch { }
    }

    private string CreateComic(string name, string? xml = "<ComicInfo><Series>Original</Series></ComicInfo>", string? comment = null, byte[]? page = null)
    {
        string path = Path.Combine(_comics, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (string entry in new[] { "001.jpg", "002.jpg" })
        {
            using var stream = zip.CreateEntry(entry).Open();
            stream.Write(page ?? Jpeg);
        }
        if (xml != null)
        {
            using var writer = new StreamWriter(zip.CreateEntry("ComicInfo.xml").Open());
            writer.Write(xml);
        }
        if (comment != null) zip.Comment = comment;
        return path;
    }

    private static string? ReadXml(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("ComicInfo.xml");
        if (entry == null) return null;
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("remove-page")]
    public void Writes_PreserveElementsTheModelDoesNotKnow(string operation)
    {
        string comic = CreateComic("a.cbz", "<ComicInfo><Translator>Zed</Translator><Series>S</Series><GTIN>978</GTIN><Custom a=\"1\"><Nested>x</Nested></Custom></ComicInfo>");

        if (operation == "edit") _editor.EditMetadata(comic, c => c.Writer = "W");
        else Assert.True(_editor.RemoveArchivePages(comic, new[] { 0 }).Success);

        string xml = ReadXml(comic)!;
        Assert.Contains("<Translator>Zed</Translator>", xml);
        Assert.Contains("<GTIN>978</GTIN>", xml);
        Assert.Contains("<Nested>x</Nested>", xml);
        Assert.Equal("S", _editor.ReadMetadata(comic).Series);
    }

    [Fact]
    public void RestoreBatchJob_FindsConvertedAndRenamedComics()
    {
        string cbr = CreateComic("converted.cbr");
        string cbz = CreateComic("renamed.cbz");
        foreach (string file in new[] { cbr, cbz })
        {
            _editor.EditMetadata(file, c => c.Series = "Wrong", batchJobId: "batch_moves");
        }
        string converted = Path.ChangeExtension(cbr, ".cbz");
        string renamed = ComicFileRenamer.RenameFile(ComicFileRenamer.RenameFile(cbz, "step.cbz"), "final.cbz");

        var report = new MetadataBackupService().RestoreBatchJob("batch_moves");

        Assert.Equal(0, report.Failed);
        Assert.Equal(2, report.Restored);
        Assert.Equal("Original", _editor.ReadMetadata(converted).Series);
        Assert.Equal("Original", _editor.ReadMetadata(renamed).Series);
    }

    [Fact]
    public void PathMove_DoesNotClaimSnapshotsOfALaterFileAtTheOldPath()
    {
        string first = CreateComic("x.cbz");
        _editor.EditMetadata(first, c => c.Series = "First");
        string moved = ComicFileRenamer.RenameFile(first, "y.cbz");
        string second = CreateComic("x.cbz");
        _editor.EditMetadata(second, c => c.Series = "Second");

        var service = new MetadataBackupService();
        Assert.Single(service.ListBackups(moved));
        Assert.Single(service.ListBackups(second));
    }

    [Fact]
    public void Retention_NeverSplitsABatch()
    {
        var service = new MetadataBackupService();
        service.CreateBackup("/comics/old.cbz", "<ComicInfo/>", "EditMetadata");
        int size = MetadataBackupService.MaxRetainedBackups + 100;
        for (int i = 0; i < size; i++)
        {
            service.CreateBackup($"/comics/{i}.cbz", "<ComicInfo/>", "EditMetadata", batchJobId: "batch_big");
        }
        service.Flush();

        Assert.Equal(size, service.GetBatchJobAffectedPaths("batch_big").Count);
        Assert.Empty(service.ListBackups("/comics/old.cbz"));
    }

    [Fact]
    public void DirectoryUpdate_CanBeRolledBack_AndReportsFailures()
    {
        string good = CreateComic("good.cbz");
        File.WriteAllText(Path.Combine(_comics, "broken.cbz"), "not a zip");

        using var patch = JsonDocument.Parse("{\"Series\":\"Wrong\"}");
        using var result = JsonDocument.Parse(ComicTools.UpdateComicMetadata(_comics, patch.RootElement, dryRun: false));

        var failure = result.RootElement.GetProperty("Failures").EnumerateArray().Single();
        Assert.EndsWith("broken.cbz", failure.GetProperty("Path").GetString());
        Assert.False(string.IsNullOrEmpty(failure.GetProperty("Error").GetString()));

        new MetadataBackupService().RestoreBatchJob(result.RootElement.GetProperty("BatchJobId").GetString()!);
        Assert.Equal("Original", _editor.ReadMetadata(good).Series);
    }

    [Fact]
    public void RestoreBackup_RejectsAnotherComicsSnapshot()
    {
        string batman = CreateComic("batman.cbz", "<ComicInfo><Series>Batman</Series></ComicInfo>");
        string tintin = CreateComic("tintin.cbz", "<ComicInfo><Series>Tintin</Series></ComicInfo>");
        _editor.EditMetadata(batman, c => c.Year = 2016);
        var service = new MetadataBackupService();

        Assert.Throws<InvalidOperationException>(() => service.RestoreBackup(tintin, service.ListBackups(batman)[0].Id));
        Assert.Equal("Tintin", _editor.ReadMetadata(tintin).Series);
    }

    [Fact]
    public void RestoreBackup_CanItselfBeUndone_AndIsRepeatable()
    {
        string comic = CreateComic("a.cbz");
        _editor.EditMetadata(comic, c => c.Series = "Edited");
        var service = new MetadataBackupService();

        service.RestoreBackup(comic);
        service.RestoreBackup(comic);
        Assert.Equal("Original", _editor.ReadMetadata(comic).Series);

        string undoId = service.ListBackups(comic).Last(b => b.OperationType == MetadataBackupService.RestoreUndoOperation).Id;
        service.RestoreBackup(comic, undoId);
        Assert.Equal("Edited", _editor.ReadMetadata(comic).Series);
    }

    [Fact]
    public void LegacyCommentTags_SurvivePageRemovalAndRestore()
    {
        string stripped = CreateComic("stripped.cbz", xml: null, LegacyComment);
        Assert.True(_editor.RemoveArchivePages(stripped, new[] { 0 }).Success);
        Assert.Equal("Legacy Series", _editor.ReadMetadata(stripped).Series);

        string edited = CreateComic("edited.cbz", xml: null, LegacyComment);
        _editor.EditMetadata(edited, c => c.Series = "Wrong");
        new MetadataBackupService().RestoreBackup(edited);
        Assert.Equal("Legacy Series", _editor.ReadMetadata(edited).Series);
        Assert.Equal("7", _editor.ReadMetadata(edited).Number);
    }

    [Fact]
    public void LegacyCommentTags_AreMergedWhenXmlAlsoExists()
    {
        string comic = CreateComic("both.cbz", comment: LegacyComment);
        _editor.EditMetadata(comic, c => c.Writer = "W");

        Assert.Equal("Original", _editor.ReadMetadata(comic).Series);
        Assert.Equal("7", _editor.ReadMetadata(comic).Number);
    }

    [Fact]
    public void RestoringAnUntaggedComic_RemovesComicInfo()
    {
        string comic = CreateComic("untagged.cbz", xml: null);
        _editor.EditMetadata(comic, c => c.Series = "Wrong");
        new MetadataBackupService().RestoreBackup(comic);

        Assert.Null(ReadXml(comic));
    }

    [Fact]
    public void RecoveryJournal_IsKeptWhileFilesAreUnavailable()
    {
        var service = new MetadataBackupService();
        string offline = Path.Combine(_root, "unmounted");
        string comic = Path.Combine(offline, "a.cbz");
        string original = comic + ".orig.bak.1";
        var journal = new BatchRollbackJournal("b", "1", DateTime.UtcNow.ToString("o"), "Swapping",
            new List<BatchRollbackItemPlan> { new(comic, Path.Combine(offline, "staged"), original, null, "", false) });
        string journalPath = Path.Combine(service.BackupDirectory, "batch_rollback_b_1.journal.json");
        File.WriteAllText(journalPath, JsonSerializer.Serialize(journal));

        service.RecoverPendingBatchJournals();
        Assert.True(File.Exists(journalPath));

        Directory.CreateDirectory(offline);
        File.WriteAllText(original, "original");
        service.RecoverPendingBatchJournals();
        Assert.False(File.Exists(journalPath));
        Assert.Equal("original", File.ReadAllText(comic));
    }

    [Fact]
    public void Edits_StageBesideTheComic_AndLeaveNothingBehind()
    {
        string comic = CreateComic("a.cbz");
        Assert.Equal(_comics, Path.GetDirectoryName(ArchiveSwapService.CreateStagingPath(comic)));

        _editor.EditMetadata(comic, c => c.Series = "Edited");
        _editor.EditMetadata(CreateComic("b.cbr"), c => c.Series = "Edited");
        Assert.Throws<InvalidOperationException>(() => _editor.EditMetadata(comic, _ => throw new InvalidOperationException()));

        Assert.Equal(new[] { "a.cbz", "b.cbz" }, Directory.GetFiles(_comics).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void SwapIntoPlace_KeepsTheOriginalWhenTheSwapFails()
    {
        string source = CreateComic("a.cbr");
        string occupied = CreateComic("a.cbz");
        string staged = ArchiveSwapService.CreateStagingPath(occupied);
        File.WriteAllText(staged, "staged");
        byte[] before = File.ReadAllBytes(occupied);

        Assert.ThrowsAny<IOException>(() => ArchiveSwapService.SwapIntoPlace(staged, source, occupied));
        Assert.True(File.Exists(source));
        Assert.Equal(before, File.ReadAllBytes(occupied));
    }

    [Fact]
    public void RenameFile_CaseOnlyCollision_LeavesBothFiles()
    {
        string lower = CreateComic("batman.cbz");
        if (File.Exists(Path.Combine(_comics, "Batman.cbz"))) return; // Case-insensitive filesystem: no collision possible
        CreateComic("Batman.cbz");

        Assert.Throws<IOException>(() => ComicFileRenamer.RenameFile(lower, "Batman.cbz"));
        Assert.Equal(new[] { "Batman.cbz", "batman.cbz" }, Directory.GetFiles(_comics).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(".bashrc")]
    [InlineData("other.cbz")]
    [InlineData("existing.jpg")]
    public void ExtractCoverImage_RefusesUnsafeOutputPaths(string target)
    {
        string comic = CreateComic("a.cbz");
        string output = Path.Combine(_comics, target);
        File.WriteAllText(output, "precious");

        Assert.ThrowsAny<Exception>(() => ComicTools.ExtractCoverImage(comic, outputPath: output));
        Assert.Equal("precious", File.ReadAllText(output));
    }

    [Fact]
    public void ExtractCoverImage_RejectsPagesThatAreNotImages()
    {
        string comic = CreateComic("evil.cbz", page: "#!/bin/sh"u8.ToArray());
        string output = Path.Combine(_comics, "out.jpg");

        Assert.Throws<InvalidDataException>(() => ComicTools.ExtractCoverImage(comic, outputPath: output));
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void ExtractCoverImage_ReturnsARealImageBlock()
    {
        var content = ComicTools.ExtractCoverImage(CreateComic("a.cbz"), returnBase64: true);
        Assert.Equal("image/jpeg", content.OfType<ImageContentBlock>().Single().MimeType);
    }

    [Fact]
    public void Sandbox_ResolvesSymlinkedParentDirectories()
    {
        string outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.Move(CreateComic("secret.cbz"), Path.Combine(outside, "secret.cbz"));
        string link = Path.Combine(_comics, "link");
        try
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            return; // Creating symlinks needs elevation on Windows
        }

        string viaLink = Path.Combine(link, "secret.cbz");
        Assert.Throws<UnauthorizedAccessException>(() => ComicTools.ReadComicMetadata(viaLink));
        Assert.DoesNotContain("secret", ComicTools.ScanComics(_comics, recursive: true));
        Assert.Equal(ArchiveSecurity.ResolveRealPath(Path.Combine(outside, "secret.cbz")), ArchiveSecurity.ResolveRealPath(viaLink));
    }
}
