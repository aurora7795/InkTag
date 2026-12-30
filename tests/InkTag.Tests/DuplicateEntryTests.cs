using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using InkTag.Core;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.Zip;
using Xunit;

namespace InkTag.Tests;

/// <summary>
/// Archives holding two entries with the same name (or names differing only in case) must not lose a page when edited.
/// </summary>
[Collection("ProcessStateTests")]
public class DuplicateEntryTests : IDisposable
{
    private readonly string _testDir;

    public DuplicateEntryTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "InkTagDuplicateEntryTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try { Directory.Delete(_testDir, true); } catch { }
        }
    }

    private string CreateCbz(string name, params (string Entry, string Content)[] entries)
    {
        string path = Path.Combine(_testDir, name);
        using var stream = File.OpenWrite(path);
        using var writer = new ZipWriter(stream, new ZipWriterOptions(CompressionType.Deflate));
        foreach (var (entry, content) in entries)
        {
            string tempFile = Path.Combine(_testDir, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(tempFile, content);
            writer.Write(entry, tempFile);
            File.Delete(tempFile);
        }
        return path;
    }

    private static List<string> ReadPageContents(string cbzPath)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(cbzPath);
        return zip.Entries
            .Where(e => e.FullName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            .Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); })
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public void EditMetadata_ExactDuplicateNames_KeepsEveryPage()
    {
        string cbz = CreateCbz("dup.cbz", ("001.jpg", "page-A"), ("001.jpg", "page-B"), ("002.jpg", "page-C"));

        new MetadataEditor().EditMetadata(cbz, c => c.Title = "Edited");

        Assert.Equal(new[] { "page-A", "page-B", "page-C" }, ReadPageContents(cbz));
        Assert.Equal("Edited", new MetadataEditor().ReadMetadata(cbz).Title);
    }

    [Fact]
    public void EditMetadata_CaseOnlyDuplicateNames_KeepsEveryPage()
    {
        string cbz = CreateCbz("case.cbz", ("001.jpg", "page-A"), ("001.JPG", "page-B"), ("Dir/a.jpg", "page-C"), ("dir/A.jpg", "page-D"));

        new MetadataEditor().EditMetadata(cbz, c => c.Title = "Edited");

        Assert.Equal(new[] { "page-A", "page-B", "page-C", "page-D" }, ReadPageContents(cbz));
    }

    [Fact]
    public void EditMetadata_GeneratedNameClashingWithRealEntry_KeepsEveryPage()
    {
        string cbz = CreateCbz("clash.cbz", ("001.jpg", "page-A"), ("001.jpg", "page-B"), ("001 (2).jpg", "page-C"));

        new MetadataEditor().EditMetadata(cbz, c => c.Title = "Edited");

        Assert.Equal(new[] { "page-A", "page-B", "page-C" }, ReadPageContents(cbz));
    }

    [Fact]
    public void EditMetadata_DuplicateComicInfo_StaysEditable()
    {
        string cbz = CreateCbz("dupxml.cbz",
            ("001.jpg", "page-A"),
            ("ComicInfo.xml", "<ComicInfo><Title>First</Title></ComicInfo>"),
            ("ComicInfo.xml", "<ComicInfo><Title>Second</Title></ComicInfo>"));

        new MetadataEditor().EditMetadata(cbz, c => c.Writer = "Someone");

        using var zip = System.IO.Compression.ZipFile.OpenRead(cbz);
        Assert.Single(zip.Entries, e => e.FullName.Equals("ComicInfo.xml", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Someone", new MetadataEditor().ReadMetadata(cbz).Writer);
        Assert.Equal(new[] { "page-A" }, ReadPageContents(cbz));
    }

    [Fact]
    public void RemoveArchivePages_ExactDuplicateNames_RemovesOnlyTheChosenPage()
    {
        string cbz = CreateCbz("rm.cbz", ("001.jpg", "page-A"), ("001.jpg", "page-B"), ("002.jpg", "page-C"));

        var result = new MetadataEditor().RemoveArchivePages(cbz, new[] { 0 });

        Assert.True(result.Success);
        Assert.Equal(3, result.OriginalPageCount);
        Assert.Equal(2, ReadPageContents(cbz).Count);
    }
}
