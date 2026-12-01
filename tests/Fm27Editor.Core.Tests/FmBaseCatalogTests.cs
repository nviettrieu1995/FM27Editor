using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class FmBaseCatalogTests
{
    [Fact] public void AttachmentNamesGiveLayoutsButNeverInventRoleData()
    {
        var entries = FmBaseCatalog.ParseTactics("<span>GYR - BEAST 4231 FM27.fmf</span><span>GYR - RED GUARDIAN 343 FM27.fmf</span><span>Unknown FM27.fmf</span>", new("https://fm-base.co.uk/threads/example.1/"));
        Assert.Equal(3, entries.Count);
        Assert.Equal("4-2-3-1", entries[0].Formation);
        Assert.Equal("3-4-3", entries[1].Formation);
        Assert.Null(entries[2].Formation);
        Assert.All(entries, e => Assert.False(e.HasVerifiedRoles));
    }
    [Fact] public void ThreadsAreDeduplicatedAndOnlyFmBaseLinksAreImported()
    {
        var items = FmBaseCatalog.ParseThreads("<a href='/threads/gyr.197607/'>GYR FM27</a><a href='/threads/gyr.197607/post-1'>Yesterday</a><a href='https://other.test/threads/bad.1/'>Bad</a>");
        Assert.Single(items); Assert.Equal("GYR FM27", items[0].Title);
        Assert.Throws<ArgumentException>(() => FmBaseCatalog.ValidateSource(new("https://other.test/threads/test/")));
    }
}
