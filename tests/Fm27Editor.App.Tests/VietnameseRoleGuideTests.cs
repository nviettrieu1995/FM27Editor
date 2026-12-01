using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

public sealed class VietnameseRoleGuideTests : IDisposable
{
    public VietnameseRoleGuideTests() => LanguageSetting.Set(AppLanguage.Vietnamese);
    public void Dispose() => LanguageSetting.Set(AppLanguage.English);

    [Fact]
    public void RoleGuideAndEditButtonsSpeakNaturalVietnamese()
    {
        var world = new TestWorld();
        var p = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
        var role = RoleScores.All.Single(r => r.Code == "AM (A)");
        Assert.Equal("Tấn công", WonderkidRoleGuide.Duty(role));
        var text = WonderkidRoleGuide.Explain(p, role, PlayerPosition.AttackingMidCentral, TacticalStyle.Possession);
        Assert.Contains("Chỉ số trọng tâm", text);
        Assert.Contains("Chuyên tạo đột biến", text);
        Assert.DoesNotContain("Key attributes", text);
    }
}

public sealed class LanguageSwitchTests : IDisposable
{
    public void Dispose() => LanguageSetting.Set(AppLanguage.English);

    [Fact]
    public void SharedLabelListsFollowALanguageSwitchMadeAfterFirstUse()
    {
        LanguageSetting.Set(AppLanguage.English);
        Assert.Equal("Overview", MainWindow.InformationPages[0]);
        Assert.Equal("All", MainWindow.TraitStatusFilters[0]);
        LanguageSetting.Set(AppLanguage.Vietnamese);
        Assert.NotEqual("Overview", MainWindow.InformationPages[0]);
        Assert.NotEqual("All", MainWindow.TraitStatusFilters[0]);
    }
}
