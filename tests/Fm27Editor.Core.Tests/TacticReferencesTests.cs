using Fm27Editor.Core.Players;
namespace Fm27Editor.Core.Tests;
public class TacticReferencesTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=abc")]
    [InlineData("https://youtu.be/abc")]
    [InlineData("https://www.reddit.com/r/footballmanagergames/comments/abc/")]
    [InlineData("https://fm-base.co.uk/threads/example.123/")]
    public void AcceptsPublicReferenceSources(string url) => Assert.Equal("https", TacticReferences.Validate(url).Scheme);
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://youtube.com.evil.test/video")]
    [InlineData("https://user@youtube.com/video")]
    [InlineData("http://reddit.com/")]
    [InlineData("https://youtube.com:8443/")]
    public void RejectsUnsupportedLinks(string url) => Assert.Throws<ArgumentException>(() => TacticReferences.Validate(url));
    [Fact] public void RoundTripsUnknownFormationAndExplicitVersion()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "references.json");
        try {
            var expected = new TacticReference("Bài tham khảo", "https://www.youtube.com/watch?v=abc", "FM24", null);
            TacticReferences.Save(path, [expected]);
            Assert.Equal(expected, Assert.Single(TacticReferences.Read(path)));
            Assert.Null(Assert.Single(TacticReferences.Read(path)).Formation);
        } finally { if (File.Exists(path)) File.Delete(path); if (Directory.Exists(directory)) Directory.Delete(directory); }
    }
}
