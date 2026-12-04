using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Offsets;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

public class StaffDepartmentAuditorTests
{
    static readonly ClubInfo OurClub = new(0x9000, "Test FC", "Test FC");
    static readonly ClubInfo RivalClub = new(0x9100, "Rival FC", "Rival FC");

    static StaffRecord MakeStaff(
        int id,
        string name,
        short? jobCode = 2,
        ClubInfo? club = null,
        bool isManager = false,
        short ca = 130,
        short pa = 150,
        params (StaffAttribute Attribute, int Value)[] attributes)
    {
        var bytes = new byte[Enum.GetValues<StaffAttribute>().Length];
        Array.Fill(bytes, (byte)5);
        foreach (var (attr, value) in attributes)
            bytes[(int)attr] = (byte)value;

        return new StaffRecord
        {
            Address = 0x1000_0000UL + (ulong)id * 0x100,
            StaffAddress = 0x1000_0000UL + (ulong)id * 0x100 - 0x40,
            Id = id,
            FirstName = name,
            LastName = "",
            CommonName = name,
            Club = club,
            JobCode = jobCode,
            CurrentAbility = ca,
            PotentialAbility = pa,
            Attributes = bytes,
            Personality = new byte[8],
            Kind = new StaffKind(0, 0, 0, null, isManager),
        };
    }

    [Fact]
    public void Audit_returns_all_eleven_categories_with_best_coaches_and_ratings()
    {
        var gkCoach = MakeStaff(1, "GK Specialist", 34, OurClub, attributes:
        [
            (StaffAttribute.CoachingGoalkeeping, 20),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);
        var fitnessCoach = MakeStaff(2, "Fitness Specialist", 26, OurClub, attributes:
        [
            (StaffAttribute.CoachingFitness, 20),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);
        var attackCoach = MakeStaff(3, "Attack Coach", 2, OurClub, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 19), (StaffAttribute.CoachingTactical, 18),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);
        var scout = MakeStaff(4, "Chief Scout", 44, OurClub, attributes:
        [
            (StaffAttribute.CoachingFitness, 20), (StaffAttribute.CoachingGoalkeeping, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);

        var report = StaffDepartmentAuditor.Audit([gkCoach, fitnessCoach, attackCoach, scout]);

        Assert.Equal(11, report.Categories.Count);
        var shotStopping = report.Categories.Single(c => c.Category == TrainingCategory.GoalkeepingShotStopping);
        Assert.Same(gkCoach, shotStopping.BestCoach);
        Assert.Equal(TrainingRatings.Stars(gkCoach, TrainingCategory.GoalkeepingShotStopping), shotStopping.BestStars);

        var strength = report.Categories.Single(c => c.Category == TrainingCategory.Strength);
        Assert.Same(fitnessCoach, strength.BestCoach);
        Assert.Equal(TrainingRatings.Stars(fitnessCoach, TrainingCategory.Strength), strength.BestStars);

        var attTech = report.Categories.Single(c => c.Category == TrainingCategory.AttackingTechnical);
        Assert.Same(attackCoach, attTech.BestCoach);

        // Non-coaching scout is never picked as a coach
        Assert.DoesNotContain(report.CoachWorkloads, w => ReferenceEquals(w.Coach, scout));
        Assert.DoesNotContain(report.Categories, c => ReferenceEquals(c.BestCoach, scout));
    }

    [Fact]
    public void Audit_detects_overloaded_coaches_when_understaffed_and_balances_when_covered()
    {
        var loneCoach = MakeStaff(10, "Sole Coach", 2, OurClub, attributes:
        [
            (StaffAttribute.CoachingAttacking, 18), (StaffAttribute.CoachingDefending, 18),
            (StaffAttribute.CoachingPossession, 18), (StaffAttribute.CoachingTactical, 18),
            (StaffAttribute.CoachingTechnical, 18), (StaffAttribute.CoachingFitness, 18),
            (StaffAttribute.CoachingGoalkeeping, 18), (StaffAttribute.SetPieces, 18),
            (StaffAttribute.TacticalKnowledge, 18),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);

        var singleReport = StaffDepartmentAuditor.Audit([loneCoach]);
        var overloaded = Assert.Single(singleReport.OverloadedCoaches);
        Assert.Same(loneCoach, overloaded.Coach);
        Assert.Equal(11, overloaded.AssignedCategories.Count);
        Assert.Equal(StaffWorkloadLevel.Overloaded, overloaded.WorkloadLevel);

        // With 11 capable coaches (1 superstar + 10 solid coaches), optimal assignment distributes 1 per coach
        var coaches = new List<StaffRecord>
        {
            MakeStaff(100, "Superstar", 2, OurClub, ca: 180, attributes:
            [
                (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingDefending, 20),
                (StaffAttribute.CoachingPossession, 20), (StaffAttribute.CoachingTactical, 20),
                (StaffAttribute.CoachingTechnical, 20), (StaffAttribute.CoachingFitness, 20),
                (StaffAttribute.CoachingGoalkeeping, 20), (StaffAttribute.SetPieces, 20),
                (StaffAttribute.TacticalKnowledge, 20),
                (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
            ]),
        };
        for (int i = 1; i <= 10; i++)
        {
            coaches.Add(MakeStaff(100 + i, $"Solid {i}", 2, OurClub, ca: 150, attributes:
            [
                (StaffAttribute.CoachingAttacking, 17), (StaffAttribute.CoachingDefending, 17),
                (StaffAttribute.CoachingPossession, 17), (StaffAttribute.CoachingTactical, 17),
                (StaffAttribute.CoachingTechnical, 17), (StaffAttribute.CoachingFitness, 17),
                (StaffAttribute.CoachingGoalkeeping, 17), (StaffAttribute.SetPieces, 17),
                (StaffAttribute.TacticalKnowledge, 17),
                (StaffAttribute.Determination, 17), (StaffAttribute.Authority, 17), (StaffAttribute.Motivating, 17),
            ]));
        }

        var fullReport = StaffDepartmentAuditor.Audit(coaches);
        Assert.Empty(fullReport.OverloadedCoaches);
        Assert.All(fullReport.CoachWorkloads, w => Assert.Single(w.AssignedCategories));
    }

    [Fact]
    public void Audit_flags_bottleneck_categories_below_three_and_half_stars()
    {
        var coach = MakeStaff(20, "Outfield Only", 2, OurClub, attributes:
        [
            (StaffAttribute.CoachingAttacking, 19), (StaffAttribute.CoachingTechnical, 19),
            (StaffAttribute.CoachingTactical, 18), (StaffAttribute.CoachingDefending, 18),
            (StaffAttribute.CoachingPossession, 18),
            (StaffAttribute.CoachingGoalkeeping, 2), (StaffAttribute.SetPieces, 3), (StaffAttribute.TacticalKnowledge, 6),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);

        var report = StaffDepartmentAuditor.Audit([coach]);

        var setPieces = report.Categories.Single(c => c.Category == TrainingCategory.SetPieces);
        Assert.True(setPieces.AssignedStars < 3.5);
        Assert.True(setPieces.IsBottleneck);
        Assert.Contains(report.BottleneckCategories, c => c.Category == TrainingCategory.SetPieces);

        var gkShot = report.Categories.Single(c => c.Category == TrainingCategory.GoalkeepingShotStopping);
        Assert.True(gkShot.IsBottleneck);

        var attTech = report.Categories.Single(c => c.Category == TrainingCategory.AttackingTechnical);
        Assert.True(attTech.AssignedStars >= 3.5);
        Assert.False(attTech.IsBottleneck);
    }

    [Fact]
    public void Audit_summarizes_roles_allowances_and_scouting_knowledge_gaps()
    {
        var coach = MakeStaff(30, "Coach A", 2, OurClub);
        var scout = MakeStaff(31, "Scout A", 14, OurClub);
        var physio = MakeStaff(32, "Physio A", 12, OurClub);

        var values = StaffAllowanceAccess.AllFields.ToDictionary(f => f, _ => (byte)0);
        values[StaffAllowanceField.CoachesFirstTeam] = 2;
        values[StaffAllowanceField.Scouts] = 4;
        var allowances = new StaffAllowanceSnapshot(0x5000, 0x6000, values, new byte[StaffAllowanceAccess.BlockSize]);

        var knowledge = new Dictionary<ulong, IReadOnlyList<StaffKnowledgeRow>>
        {
            [scout.Address] =
            [
                new(0x7001, "England", 100, "", 0, 0, 0),
                new(0x7002, "Brazil", 85, "", 0, 0, 0),
                new(0x7003, "Germany", 25, "", 0, 0, 0),
            ],
        };

        var report = StaffDepartmentAuditor.Audit(
            [coach, scout, physio],
            allowances,
            knowledge,
            ["England", "Brazil", "Germany", "Argentina"]);

        Assert.True(report.Allowances.IsAvailable);
        Assert.Equal(1, report.Allowances.CoachesUsed);
        Assert.Equal(2, report.Allowances.ExtraCoachesAllowed);
        Assert.Equal(1, report.Allowances.ScoutsUsed);
        Assert.Equal(4, report.Allowances.ExtraScoutsAllowed);
        Assert.Equal(1, report.Allowances.PhysiosUsed);

        Assert.True(report.Knowledge.IsAvailable);
        Assert.Equal(2, report.Knowledge.StrongNationCount);
        Assert.Contains("Germany", report.Knowledge.KeyNationGaps);
        Assert.Contains("Argentina", report.Knowledge.KeyNationGaps);
        Assert.DoesNotContain("England", report.Knowledge.KeyNationGaps);
        Assert.DoesNotContain("Brazil", report.Knowledge.KeyNationGaps);
    }

    [Fact]
    public void FindReplacements_ranks_unattached_and_expiring_candidates_excluding_current_club()
    {
        var today = new DateOnly(2027, 1, 1);

        var ownCoach = MakeStaff(40, "Own Superstar", 2, OurClub, ca: 180, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);
        var freeBest = MakeStaff(41, "Free Elite", null, null, ca: 165, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 19),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]);
        var freeSecond = MakeStaff(42, "Free Good", null, null, ca: 145, attributes:
        [
            (StaffAttribute.CoachingAttacking, 16), (StaffAttribute.CoachingTechnical, 16),
            (StaffAttribute.Determination, 15), (StaffAttribute.Authority, 15), (StaffAttribute.Motivating, 15),
        ]);
        var expiringRival = MakeStaff(43, "Expiring Rival", 2, RivalClub, ca: 160, attributes:
        [
            (StaffAttribute.CoachingAttacking, 18), (StaffAttribute.CoachingTechnical, 18),
            (StaffAttribute.Determination, 17), (StaffAttribute.Authority, 17), (StaffAttribute.Motivating, 17),
        ]);
        var lockedRival = MakeStaff(44, "Locked Rival", 2, RivalClub, ca: 180, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);
        var freeManager = MakeStaff(45, "Free Manager", null, null, isManager: true, ca: 190, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);

        var expiries = new Dictionary<ulong, DateOnly?>
        {
            [expiringRival.Address] = new DateOnly(2027, 5, 31),
            [lockedRival.Address] = new DateOnly(2029, 6, 30),
        };

        var results = StaffDepartmentAuditor.FindReplacements(
            [ownCoach, freeSecond, expiringRival, freeBest, lockedRival, freeManager],
            TrainingCategory.AttackingTechnical,
            excludeClubAddress: OurClub.Address,
            today: today,
            contractExpiryLookup: s => expiries.GetValueOrDefault(s.Address));

        Assert.Equal(["Free Elite", "Expiring Rival", "Free Good"], results.Select(r => r.Staff.DisplayName).ToArray());
        Assert.True(results[0].IsFreeAgent);
        Assert.True(results[1].IsExpiringSoon);
        Assert.Equal(new DateOnly(2027, 5, 31), results[1].ContractExpires);

        var freeScout = MakeStaff(50, "Free Scout", null, null, attributes:
        [
            (StaffAttribute.JudgingPlayerAbility, 19), (StaffAttribute.JudgingPlayerPotential, 20),
        ]);
        var freePhysio = MakeStaff(51, "Free Physio", null, null, attributes:
        [
            (StaffAttribute.Physiotherapy, 20), (StaffAttribute.SportsScience, 16),
        ]);

        var scouts = StaffDepartmentAuditor.FindScoutReplacements([freeScout, freePhysio, ownCoach], OurClub.Address);
        Assert.Equal("Free Scout", scouts[0].Staff.DisplayName);

        var physios = StaffDepartmentAuditor.FindPhysioReplacements([freeScout, freePhysio, ownCoach], OurClub.Address);
        Assert.Equal("Free Physio", physios[0].Staff.DisplayName);
    }

    [Fact]
    public void IsCoachingJob_returns_false_for_null_and_FindReplacements_excludes_null_job_non_coaches()
    {
        Assert.False(StaffDepartmentAuditor.IsCoachingJob(null));
        Assert.True(StaffDepartmentAuditor.IsCoachingJob(2));

        var nullJobClubStaff = MakeStaff(60, "Unassigned Club Staff", null, OurClub, attributes:
        [
            (StaffAttribute.CoachingAttacking, 20), (StaffAttribute.CoachingTechnical, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);
        var audit = StaffDepartmentAuditor.Audit([nullJobClubStaff]);
        Assert.Empty(audit.CoachWorkloads);
        Assert.All(audit.Categories, c => Assert.Null(c.BestCoach));

        var freeScout = MakeStaff(61, "Free Scout", null, null, attributes:
        [
            (StaffAttribute.JudgingPlayerAbility, 20), (StaffAttribute.JudgingPlayerPotential, 20),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);
        var freePhysio = MakeStaff(62, "Free Physio", null, null, attributes:
        [
            (StaffAttribute.Physiotherapy, 20), (StaffAttribute.SportsScience, 18),
            (StaffAttribute.Determination, 20), (StaffAttribute.Authority, 20), (StaffAttribute.Motivating, 20),
        ]);

        var scoutRoles = new byte[Enum.GetValues<StaffRole>().Length];
        scoutRoles[(int)StaffRole.Scout] = 20;
        scoutRoles[(int)StaffRole.Coach] = 1;
        var freeScoutWithRoles = MakeStaff(63, "Role Scout", null, null, attributes:
        [
            (StaffAttribute.CoachingAttacking, 15), (StaffAttribute.CoachingTechnical, 15),
            (StaffAttribute.Determination, 18), (StaffAttribute.Authority, 18), (StaffAttribute.Motivating, 18),
        ]) with { Roles = scoutRoles };

        var coachReplacements = StaffDepartmentAuditor.FindReplacements(
            [freeScout, freePhysio, freeScoutWithRoles],
            TrainingCategory.AttackingTechnical,
            excludeClubAddress: OurClub.Address);

        Assert.Empty(coachReplacements);
    }
}
