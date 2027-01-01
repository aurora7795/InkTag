using System.IO;
using InkTag.Core;
using InkTag.Gui.ViewModels;
using Xunit;

namespace InkTag.Tests;

public class ComicStatusFlagsTests
{
    private static ComicItemViewModel Make(ComicInfo info, bool hasXml = true) =>
        new(Path.Combine(Path.GetTempPath(), "x.cbz"), info, hasXml);

    private static void AssertOnly(ComicItemViewModel c, string expected)
    {
        Assert.Equal(expected == "ERROR", c.IsStatusError);
        Assert.Equal(expected == "UNTAGGED", c.IsStatusUntagged);
        Assert.Equal(expected == "MODIFIED", c.IsStatusModified);
        Assert.Equal(expected == "TAGGED", c.IsStatusTagged);
        Assert.Equal(expected, c.StatusBadgeText);
    }

    [Fact]
    public void NoMetadata_IsUntaggedOnly() =>
        AssertOnly(Make(new ComicInfo(), hasXml: false), "UNTAGGED");

    [Fact]
    public void TaggedComic_IsTaggedOnly() =>
        AssertOnly(Make(new ComicInfo { Series = "Batman", Title = "Issue" }), "TAGGED");

    [Fact]
    public void EditingTaggedComic_BecomesModified()
    {
        var c = Make(new ComicInfo { Series = "Batman", Title = "Issue" });
        c.IsDirty = true;
        AssertOnly(c, "MODIFIED");
    }

    [Fact]
    public void ReadError_WinsOverEverything()
    {
        var c = Make(new ComicInfo { Series = "Batman" });
        c.IsDirty = true;
        c.HasReadError = true;
        AssertOnly(c, "ERROR");
    }

    [Fact]
    public void StatusChanges_DoNotMarkComicDirty()
    {
        var c = Make(new ComicInfo { Series = "Batman", Title = "Issue" });
        Assert.False(c.IsDirty);

        c.HasReadError = true;
        c.HasReadError = false;

        Assert.False(c.IsDirty);
    }

    [Fact]
    public void Issue96_NoOpWritesFromBindings_DoNotMarkModified()
    {
        var c = Make(new ComicInfo { Series = "S", Title = "T" });
        c.Summary = "";            // TextBox normalising null -> ""
        c.Writer = "";
        c.Title = "T";             // same value
        c.IsBlackAndWhite = false; // CheckBox write-back on unset value
        AssertOnly(c, "TAGGED");
    }

    [Fact]
    public void Issue96_RealEdit_StillMarksModified()
    {
        var c = Make(new ComicInfo { Series = "S", Title = "T" });
        c.Title = "Changed";
        AssertOnly(c, "MODIFIED");
    }
}
