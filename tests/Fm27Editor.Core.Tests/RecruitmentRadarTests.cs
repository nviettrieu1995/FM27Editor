using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Tests;

public class RecruitmentRadarTests
{
    static readonly DateOnly Today = new(2026, 12, 3);
    static readonly RoleDefinition StrikerRole = RoleScores.All.Single(r => r.Code == "AF (A)");

    static ClubInfo Club(ulong address, string name, Gender gender = Gender.Men) =>
        new(address, name, name, gender);

    static PlayerRecord MakePlayer(
        ulong address,
        string name,
        short ca = 140,
        short pa = 155,
        int attr = 14,
        ClubInfo? club = null,
        int? wage = 25_000,
        DateOnly? expires = null,
        long? askingPrice = 10_000_000,
        Gender gender = Gender.Men,
        DateOnly? dob = null,
        PlayerPosition pos = PlayerPosition.Striker)
    {
        var raw = Enumerable.Repeat((byte)(attr * 5), 64).ToArray();
        var positions = Enumerable.Repeat((byte)1, Enum.GetValues<PlayerPosition>().Length).ToArray();
        positions[(int)pos] = 20;
        var contract = club is null && wage is null
            ? null
            : new ContractInfo(address + 0x100, wage ?? 0, expires ?? Today.AddYears(2), Today.AddYears(-1), club);

        return new PlayerRecord
        {
            Address = address,
            VtableRva = 1,
            FirstName = name,
            LastName = $"#{address}",
            CurrentAbility = ca,
            PotentialAbility = pa,
            Height = 182,
            HomeReputation = 120,
            CurrentReputation = 120,
            WorldReputation = 120,
            DateOfBirth = dob ?? new DateOnly(2002, 5, 1),
            Gender = gender,
            Contract = contract,
            GameDate = Today,
            AskingPrice = askingPrice,
            RawAttributes = raw,
            AttributeScale = 5,
            Positions = positions,
            Personality = new byte[8],
        };
    }

    [Fact]
    public void FindTargets_RespectsTransferAndWageBudgets_AndMaxOptions()
    {
        var ownClub = Club(0x1000, "My Club");
        var starter = MakePlayer(1, "Starter", ca: 130, attr: 12, club: ownClub, wage: 20_000);

        var affordable = MakePlayer(2, "Affordable", ca: 145, attr: 15, club: Club(0x2000, "Rival A"), wage: 40_000, askingPrice: 8_000_000);
        var tooExpensive = MakePlayer(3, "TooExpensive", ca: 160, attr: 17, club: Club(0x2001, "Rival B"), wage: 40_000, askingPrice: 15_000_000);
        var wageTooHigh = MakePlayer(4, "WageTooHigh", ca: 155, attr: 16, club: Club(0x2002, "Rival C"), wage: 75_000, askingPrice: 5_000_000);
        var exceedsMaxWage = MakePlayer(5, "ExceedsMaxWage", ca: 150, attr: 15, club: Club(0x2003, "Rival D"), wage: 55_000, askingPrice: 5_000_000);
        var freeAgent = MakePlayer(6, "FreeAgent", ca: 135, attr: 13, club: null, wage: null, askingPrice: null);

        var budget = new RecruitmentBudgetContext(
            OwnClubAddress: ownClub.Address,
            ClubGender: Gender.Men,
            TransferBudgetRemaining: 10_000_000,
            WageBudgetRemaining: 60_000,
            MaxWage: 50_000);

        var targets = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.HighPress,
            starter,
            budget,
            [starter, affordable, tooExpensive, wageTooHigh, exceedsMaxWage, freeAgent]);

        Assert.Equal(2, targets.Count);
        Assert.Contains(targets, t => t.Player.Address == affordable.Address);
        Assert.Contains(targets, t => t.Player.Address == freeAgent.Address);
        Assert.DoesNotContain(targets, t => t.Player.Address == tooExpensive.Address);
        Assert.DoesNotContain(targets, t => t.Player.Address == wageTooHigh.Address);
        Assert.DoesNotContain(targets, t => t.Player.Address == exceedsMaxWage.Address);
    }

    [Fact]
    public void FindTargets_DetectsBosmanWithinSixMonths_AndBypassesTransferBudget()
    {
        var ownClub = Club(0x1000, "My Club");
        var otherClub = Club(0x2000, "Selling FC");

        var bosmanBoundary = MakePlayer(10, "BosmanExact6M", ca: 145, attr: 15, club: otherClub, wage: 20_000,
            expires: Today.AddMonths(6), askingPrice: 30_000_000);
        var bosmanToday = MakePlayer(11, "BosmanToday", ca: 145, attr: 15, club: otherClub, wage: 20_000,
            expires: Today, askingPrice: 30_000_000);
        var notBosman = MakePlayer(12, "SevenMonths", ca: 145, attr: 15, club: otherClub, wage: 20_000,
            expires: Today.AddMonths(6).AddDays(1), askingPrice: 30_000_000);
        var alreadyExpired = MakePlayer(13, "AlreadyExpired", ca: 145, attr: 15, club: otherClub, wage: 20_000,
            expires: Today.AddDays(-1), askingPrice: 30_000_000);

        var budget = new RecruitmentBudgetContext(
            OwnClubAddress: ownClub.Address,
            TransferBudgetRemaining: 1_000_000);

        var results = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget,
            [bosmanBoundary, bosmanToday, notBosman, alreadyExpired]);

        Assert.Equal(2, results.Count);
        Assert.All(results, r =>
        {
            Assert.True(r.IsBosman);
            Assert.Equal(0L, r.EffectiveFee);
            Assert.True(r.Tags.HasFlag(RecruitmentTag.Bosman));
        });

        var excludedBosman = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget,
            [bosmanBoundary, bosmanToday],
            options: new RecruitmentRadarOptions(IncludeBosman: false));

        Assert.Empty(excludedBosman);
    }

    [Fact]
    public void FindTargets_DetectsReleaseClauseBargain_AndBoostsMoneyballScore()
    {
        var clubA = Club(0x2000, "Club A");
        var clubB = Club(0x2001, "Club B");

        var bargain = MakePlayer(20, "Bargain", ca: 145, attr: 15, club: clubA, wage: 25_000, askingPrice: 25_000_000);
        var regular = MakePlayer(21, "Regular", ca: 145, attr: 15, club: clubB, wage: 25_000, askingPrice: 10_000_000);
        var overpricedClause = MakePlayer(22, "OverpricedClause", ca: 145, attr: 15, club: clubB, wage: 25_000, askingPrice: 9_000_000);

        var extras = new Dictionary<ulong, RecruitmentPlayerExtras>
        {
            [bargain.Address] = new RecruitmentPlayerExtras(ReleaseClause: 8_000_000),
            [overpricedClause.Address] = new RecruitmentPlayerExtras(ReleaseClause: 15_000_000),
        };

        var budget = new RecruitmentBudgetContext(TransferBudgetRemaining: 10_000_000);

        var targets = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.CounterAttack,
            starter: null,
            budget,
            [bargain, regular, overpricedClause],
            enrichment: p => extras.GetValueOrDefault(p.Address));

        var bargainTarget = Assert.Single(targets, t => t.Player.Address == bargain.Address);
        var regularTarget = Assert.Single(targets, t => t.Player.Address == regular.Address);
        var nonBargainClause = Assert.Single(targets, t => t.Player.Address == overpricedClause.Address);

        Assert.True(bargainTarget.IsReleaseBargain);
        Assert.True(bargainTarget.Tags.HasFlag(RecruitmentTag.ReleaseBargain));
        Assert.Equal(8_000_000L, bargainTarget.EffectiveFee);
        Assert.True(bargainTarget.MoneyballScore > regularTarget.MoneyballScore);

        Assert.False(nonBargainClause.IsReleaseBargain);
        Assert.Equal(9_000_000L, nonBargainClause.EffectiveFee);
    }

    [Fact]
    public void FindTargets_AffiliateBoost_AndAffiliatesOnlyFilter()
    {
        var ownClub = Club(0x1000, "My Club");
        var affiliateClub = Club(0x3000, "Feeder FC");
        var otherClub = Club(0x4000, "Other FC");

        var affiliatePlayer = MakePlayer(30, "AffiliateTarget", ca: 140, attr: 14, club: affiliateClub, wage: 20_000, askingPrice: 5_000_000);
        var normalPlayer = MakePlayer(31, "NormalTarget", ca: 140, attr: 14, club: otherClub, wage: 20_000, askingPrice: 5_000_000);

        var budget = new RecruitmentBudgetContext(
            OwnClubAddress: ownClub.Address,
            AffiliateClubAddresses: new HashSet<ulong> { affiliateClub.Address });

        var all = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Possession,
            starter: null,
            budget,
            [normalPlayer, affiliatePlayer]);

        Assert.Equal(2, all.Count);
        Assert.Equal(affiliatePlayer.Address, all[0].Player.Address);
        Assert.True(all[0].IsAffiliate);
        Assert.True(all[0].Tags.HasFlag(RecruitmentTag.Affiliate));
        Assert.True(all[0].MoneyballScore > all[1].MoneyballScore);

        var onlyAffiliates = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Possession,
            starter: null,
            budget,
            [normalPlayer, affiliatePlayer],
            options: new RecruitmentRadarOptions(AffiliatesOnly: true));

        var single = Assert.Single(onlyAffiliates);
        Assert.Equal(affiliatePlayer.Address, single.Player.Address);
    }

    [Fact]
    public void FindTargets_LoanListedAndUnhappy_FilterAndTagCorrectly()
    {
        var club = Club(0x2000, "Rival FC");
        var loanTarget = MakePlayer(40, "LoanTarget", ca: 142, attr: 14, club: club, wage: 15_000, askingPrice: 40_000_000);
        var unhappyTarget = MakePlayer(41, "UnhappyTarget", ca: 142, attr: 14, club: club, wage: 15_000, askingPrice: 4_000_000);
        var contentTarget = MakePlayer(42, "ContentTarget", ca: 142, attr: 14, club: club, wage: 15_000, askingPrice: 4_000_000);

        var extras = new Dictionary<ulong, RecruitmentPlayerExtras>
        {
            [loanTarget.Address] = new RecruitmentPlayerExtras(IsLoanListed: true),
            [unhappyTarget.Address] = new RecruitmentPlayerExtras(IsUnhappy: true),
        };

        var budget = new RecruitmentBudgetContext(TransferBudgetRemaining: 5_000_000);

        var results = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget,
            [loanTarget, unhappyTarget, contentTarget],
            enrichment: p => extras.GetValueOrDefault(p.Address));

        Assert.Equal(3, results.Count);
        var loanRow = results.Single(r => r.Player.Address == loanTarget.Address);
        Assert.True(loanRow.IsLoanListed);
        Assert.True(loanRow.Tags.HasFlag(RecruitmentTag.LoanListed));
        Assert.Equal(0L, loanRow.EffectiveFee);

        var unhappyOnly = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget,
            [loanTarget, unhappyTarget, contentTarget],
            enrichment: p => extras.GetValueOrDefault(p.Address),
            options: new RecruitmentRadarOptions(IncludeUnhappyOnly: true));

        var only = Assert.Single(unhappyOnly);
        Assert.Equal(unhappyTarget.Address, only.Player.Address);
        Assert.True(only.IsUnhappy);
        Assert.True(only.Tags.HasFlag(RecruitmentTag.Unhappy));
    }

    [Fact]
    public void FindTargets_ComputesRoleGainVsStarter_AndEnforcesMinRoleGain()
    {
        var ownClub = Club(0x1000, "My Club");
        var otherClub = Club(0x2000, "Other FC");

        var starter = MakePlayer(50, "Starter", ca: 130, attr: 12, club: ownClub);
        var upgrade = MakePlayer(51, "Upgrade", ca: 155, attr: 16, club: otherClub);
        var downgrade = MakePlayer(52, "Downgrade", ca: 110, attr: 9, club: otherClub);

        double starterScore = TacticalScout.Rate(starter, StrikerRole, PlayerPosition.Striker, TacticalStyle.Balanced).Score;
        double upgradeScore = TacticalScout.Rate(upgrade, StrikerRole, PlayerPosition.Striker, TacticalStyle.Balanced).Score;

        var upgradesOnly = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter,
            new RecruitmentBudgetContext(OwnClubAddress: ownClub.Address),
            [starter, upgrade, downgrade],
            options: new RecruitmentRadarOptions(MinRoleGain: 5.0));

        var single = Assert.Single(upgradesOnly);
        Assert.Equal(upgrade.Address, single.Player.Address);
        Assert.Equal(upgradeScore - starterScore, single.RoleGain, 6);
    }

    [Fact]
    public void FindTargets_ExcludesWomenForMensClub_AndRespectsExcludeOwnClub()
    {
        var ownClub = Club(0x1000, "My Men Club", Gender.Men);
        var rivalMens = Club(0x2000, "Rival Men", Gender.Men);
        var rivalWomens = Club(0x3000, "Rival Women", Gender.Women);

        var starter = MakePlayer(60, "Starter", club: ownClub, gender: Gender.Men);
        var ownBackup = MakePlayer(61, "OwnBackup", club: ownClub, gender: Gender.Men);
        var maleTarget = MakePlayer(62, "MaleTarget", club: rivalMens, gender: Gender.Men);
        var femaleTarget = MakePlayer(63, "FemaleTarget", club: rivalWomens, gender: Gender.Women);

        var defaultResults = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter,
            new RecruitmentBudgetContext(OwnClubAddress: ownClub.Address, ClubGender: Gender.Men),
            [starter, ownBackup, maleTarget, femaleTarget]);

        var onlyMale = Assert.Single(defaultResults);
        Assert.Equal(maleTarget.Address, onlyMale.Player.Address);

        var compareResults = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter,
            new RecruitmentBudgetContext(OwnClubAddress: ownClub.Address, ClubGender: Gender.Men),
            [starter, ownBackup, maleTarget, femaleTarget],
            options: new RecruitmentRadarOptions(ExcludeOwnClub: false));

        Assert.Equal(2, compareResults.Count);
        Assert.Contains(compareResults, r => r.Player.Address == ownBackup.Address);
        Assert.Contains(compareResults, r => r.Player.Address == maleTarget.Address);
        Assert.DoesNotContain(compareResults, r => r.Player.Address == starter.Address);
    }

    [Fact]
    public void FindTargets_ZeroOrNullWagesAndUnknownBudgets_NeverDividesByZero()
    {
        var club = Club(0x2000, "Unknown Club", Gender.Unknown);
        var zeroWage = MakePlayer(70, "ZeroWage", ca: 135, attr: 14, club: club, wage: 0, askingPrice: 0, gender: Gender.Unknown);
        var freeAgent = MakePlayer(71, "FreeNoContract", ca: 135, attr: 14, club: null, wage: null, askingPrice: null, gender: Gender.Unknown);
        var normalWage = MakePlayer(72, "NormalWage", ca: 140, attr: 14, club: club, wage: 10_000, askingPrice: -1, gender: Gender.Unknown);

        var extras = new Dictionary<ulong, RecruitmentPlayerExtras>
        {
            [zeroWage.Address] = new RecruitmentPlayerExtras(ReleaseClause: 0),
        };

        var targets = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget: null,
            candidates: [zeroWage, freeAgent, normalWage],
            enrichment: p => extras.GetValueOrDefault(p.Address));

        Assert.Equal(3, targets.Count);

        var zeroRow = targets.Single(t => t.Player.Address == zeroWage.Address);
        Assert.Null(zeroRow.CaPerWageUnit);
        Assert.False(double.IsNaN(zeroRow.MoneyballScore) || double.IsInfinity(zeroRow.MoneyballScore));

        var freeRow = targets.Single(t => t.Player.Address == freeAgent.Address);
        Assert.Null(freeRow.CaPerWageUnit);
        Assert.True(freeRow.IsOutOfContract);
        Assert.Equal(0L, freeRow.EffectiveFee);
        Assert.False(double.IsNaN(freeRow.MoneyballScore) || double.IsInfinity(freeRow.MoneyballScore));

        var normalRow = targets.Single(t => t.Player.Address == normalWage.Address);
        Assert.NotNull(normalRow.CaPerWageUnit);
        Assert.Equal(14.0, normalRow.CaPerWageUnit!.Value, 6);
        Assert.Null(normalRow.AskingPrice);
    }

    [Fact]
    public void FindTargets_EvaluatesMaxAgeUsingEnrichmentGameDate()
    {
        var club = Club(0x2000, "Rival FC");
        // Born 2005-06-01: on 2026-05-01 is 20, on 2027-07-01 is 22
        var born2005 = MakePlayer(80, "Born2005", ca: 145, attr: 15, club: club, dob: new DateOnly(2005, 6, 1));
        born2005.GameDate = null; // No snapshot GameDate

        // Born 2006-08-01: on 2027-07-01 is 20 (passes MaxAge 21)
        var born2006 = MakePlayer(81, "Born2006", ca: 145, attr: 15, club: club, dob: new DateOnly(2006, 8, 1));
        born2006.GameDate = null;

        var liveGameDate = new DateOnly(2027, 7, 1);
        var targets = RecruitmentRadar.FindTargets(
            PlayerPosition.Striker,
            StrikerRole,
            TacticalStyle.Balanced,
            starter: null,
            budget: null,
            candidates: [born2005, born2006],
            enrichment: _ => new RecruitmentPlayerExtras(GameDate: liveGameDate),
            options: new RecruitmentRadarOptions(MaxAge: 21));

        var single = Assert.Single(targets);
        Assert.Equal(born2006.Address, single.Player.Address);
    }
}
