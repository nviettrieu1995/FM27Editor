using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;

namespace Fm27Editor.Core.Competitions;

public enum LeagueEfficiencyVerdict
{
    Unknown,
    Balanced,
    Overperformer,
    Underperformer,
}

/// <summary>Financial and facility snapshot for one club in a league efficiency table.</summary>
public sealed record ClubEfficiencyMetrics(
    string? ClubName,
    long? WageUsed,
    long? WageBudget = null,
    long? TransferBudgetRemaining = null,
    int? TrainingFacilities = null,
    int? YouthFacilities = null);

/// <summary>One club's Moneyball efficiency row combining standings, wages, facilities, and squad ability.</summary>
public sealed record LeagueEfficiencyRow(
    int LeagueRank,
    ulong ClubAddress,
    int ClubId,
    string ClubName,
    int Played,
    int Won,
    int Drawn,
    int Lost,
    int GoalsFor,
    int GoalsAgainst,
    int GoalDifference,
    int Points,
    long? WageUsed,
    long? WageBudget,
    long? TransferBudgetRemaining,
    int? TrainingFacilities,
    int? YouthFacilities,
    int SquadSize,
    double? SquadAverageCa,
    double? Top11AverageCa,
    double? PointsPerWageUnit,
    double? PointsPer100kWage,
    double? CostPerPoint,
    int? WageRank,
    int? EfficiencyRank,
    int? WageRankDelta,
    LeagueEfficiencyVerdict Verdict);

public sealed record LeagueEfficiencyReport(
    IReadOnlyList<LeagueEfficiencyRow> Rows,
    LeagueEfficiencyRow? MostEfficient,
    LeagueEfficiencyRow? BestOverperformer,
    LeagueEfficiencyRow? BiggestUnderperformer);

/// <summary>
/// Pure Moneyball League Table analyzer combining competition standings, club wages/budgets/facilities,
/// and loaded squad CA to rank clubs by Points per Wage Unit and Wage Rank vs League Rank delta.
/// </summary>
public static class LeagueEfficiencyAnalyzer
{
    public static LeagueEfficiencyReport Analyze(
        CompetitionRecord competition,
        CompetitionStandingsAccess standingsAccess,
        ClubFieldAccess? clubFieldAccess,
        IReadOnlyList<ClubEntry> clubs,
        IReadOnlyList<PlayerRecord> players,
        IReadOnlyList<CompetitionStanding>? preloadedStandings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(competition);
        ArgumentNullException.ThrowIfNull(standingsAccess);
        ArgumentNullException.ThrowIfNull(clubs);
        ArgumentNullException.ThrowIfNull(players);

        cancellationToken.ThrowIfCancellationRequested();
        var standings = preloadedStandings ?? standingsAccess.Read(competition);
        if (standings is null || standings.Count == 0)
            return new LeagueEfficiencyReport([], null, null, null);

        var clubsByAddress = clubs
            .GroupBy(c => c.Address)
            .ToDictionary(g => g.Key, g => g.First());

        var metricsByClub = new Dictionary<ulong, ClubEfficiencyMetrics>(standings.Count);
        foreach (var row in standings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            clubsByAddress.TryGetValue(row.Club, out var entry);
            long? wageUsed = null;
            long? wageBudget = null;
            long? transferBudget = null;
            int? training = null;
            int? youth = null;

            if (clubFieldAccess is not null && row.Club != 0)
            {
                wageUsed = SafeRead(clubFieldAccess, row.Club, ClubField.WageUsed);
                wageBudget = SafeRead(clubFieldAccess, row.Club, ClubField.WageBudget);
                transferBudget = SafeRead(clubFieldAccess, row.Club, ClubField.TransferBudgetRemaining);
                training = SafeReadInt(clubFieldAccess, row.Club, ClubField.Training);
                youth = SafeReadInt(clubFieldAccess, row.Club, ClubField.YouthFacilities);
            }

            metricsByClub[row.Club] = new ClubEfficiencyMetrics(
                entry?.DisplayName,
                wageUsed,
                wageBudget,
                transferBudget,
                training,
                youth);
        }

        return Analyze(standings, metricsByClub, players);
    }

    public static LeagueEfficiencyReport Analyze(
        IReadOnlyList<CompetitionStanding> standings,
        IReadOnlyDictionary<ulong, ClubEfficiencyMetrics> clubMetrics,
        IReadOnlyList<PlayerRecord> players)
    {
        ArgumentNullException.ThrowIfNull(standings);
        ArgumentNullException.ThrowIfNull(clubMetrics);
        ArgumentNullException.ThrowIfNull(players);

        if (standings.Count == 0)
            return new LeagueEfficiencyReport([], null, null, null);

        var standingClubAddrs = standings
            .Select(s => s.Club)
            .Where(addr => addr != 0)
            .ToHashSet();

        var squadByClub = players
            .Where(p => p.Club is { Address: > 0 } club && standingClubAddrs.Contains(club.Address))
            .GroupBy(p => p.Club!.Address)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var list = g.OrderByDescending(p => p.CurrentAbility).ToList();
                    double avgAll = list.Average(p => (double)p.CurrentAbility);
                    double avgTop11 = list.Take(11).Average(p => (double)p.CurrentAbility);
                    return (Count: list.Count, AvgCa: avgAll, Top11Ca: avgTop11);
                });

        // Normalize league rank from standing position (fallback to sequential if positions duplicate/zero).
        var orderedStandings = standings
            .OrderBy(s => s.Position > 0 ? s.Position : int.MaxValue)
            .ThenByDescending(s => s.Points)
            .ToList();

        var prelim = new List<LeagueEfficiencyRow>(orderedStandings.Count);
        for (int i = 0; i < orderedStandings.Count; i++)
        {
            var s = orderedStandings[i];
            int rank = s.Position > 0 ? s.Position : i + 1;
            int played = CompetitionStandingsAccess.Value(s, CompetitionStandingField.Played);
            int won = CompetitionStandingsAccess.Value(s, CompetitionStandingField.Won);
            int drawn = CompetitionStandingsAccess.Value(s, CompetitionStandingField.Drawn);
            int lost = CompetitionStandingsAccess.Value(s, CompetitionStandingField.Lost);
            int gf = CompetitionStandingsAccess.Value(s, CompetitionStandingField.GoalsFor);
            int ga = CompetitionStandingsAccess.Value(s, CompetitionStandingField.GoalsAgainst);
            int pts = CompetitionStandingsAccess.Value(s, CompetitionStandingField.Points);

            clubMetrics.TryGetValue(s.Club, out var metrics);
            string name = !string.IsNullOrWhiteSpace(metrics?.ClubName)
                ? metrics!.ClubName!
                : s.ClubId.ToString();

            long? wageUsed = metrics?.WageUsed is > 0 ? metrics.WageUsed : null;
            long? wageBudget = metrics?.WageBudget is >= 0 ? metrics.WageBudget : null;
            long? transferBudget = metrics?.TransferBudgetRemaining;
            int? training = metrics?.TrainingFacilities is >= 0 ? metrics.TrainingFacilities : null;
            int? youth = metrics?.YouthFacilities is >= 0 ? metrics.YouthFacilities : null;

            bool hasSquad = squadByClub.TryGetValue(s.Club, out var squad);
            int squadSize = hasSquad ? squad.Count : 0;
            double? squadAvgCa = hasSquad ? squad.AvgCa : null;
            double? top11AvgCa = hasSquad ? squad.Top11Ca : null;

            double? ptsPerWage = wageUsed is > 0 ? pts / (double)wageUsed.Value : null;
            double? ptsPer100k = ptsPerWage is { } ppw ? ppw * 100_000.0 : null;
            double? costPerPoint = wageUsed is > 0 && pts > 0 ? wageUsed.Value / (double)pts : null;

            prelim.Add(new LeagueEfficiencyRow(
                LeagueRank: rank,
                ClubAddress: s.Club,
                ClubId: s.ClubId,
                ClubName: name,
                Played: played,
                Won: won,
                Drawn: drawn,
                Lost: lost,
                GoalsFor: gf,
                GoalsAgainst: ga,
                GoalDifference: gf - ga,
                Points: pts,
                WageUsed: wageUsed,
                WageBudget: wageBudget,
                TransferBudgetRemaining: transferBudget,
                TrainingFacilities: training,
                YouthFacilities: youth,
                SquadSize: squadSize,
                SquadAverageCa: squadAvgCa,
                Top11AverageCa: top11AvgCa,
                PointsPerWageUnit: ptsPerWage,
                PointsPer100kWage: ptsPer100k,
                CostPerPoint: costPerPoint,
                WageRank: null,
                EfficiencyRank: null,
                WageRankDelta: null,
                Verdict: LeagueEfficiencyVerdict.Unknown));
        }

        // Assign WageRank (1 = highest wage spender among clubs with positive WageUsed)
        var wageRanks = new Dictionary<(ulong Address, int ClubId), int>();
        int wRank = 1;
        foreach (var r in prelim.Where(x => x.WageUsed is > 0)
            .OrderByDescending(x => x.WageUsed!.Value)
            .ThenBy(x => x.LeagueRank))
        {
            wageRanks[(r.ClubAddress, r.ClubId)] = wRank++;
        }

        // Assign EfficiencyRank (1 = highest PointsPerWageUnit)
        var effRanks = new Dictionary<(ulong Address, int ClubId), int>();
        int eRank = 1;
        foreach (var r in prelim.Where(x => x.PointsPerWageUnit.HasValue)
            .OrderByDescending(x => x.PointsPerWageUnit!.Value)
            .ThenBy(x => x.LeagueRank))
        {
            effRanks[(r.ClubAddress, r.ClubId)] = eRank++;
        }

        int deltaThreshold = prelim.Count <= 5 ? 1 : 2;

        var finalized = prelim
            .Select(r =>
            {
                int? wr = wageRanks.TryGetValue((r.ClubAddress, r.ClubId), out int foundW) ? foundW : null;
                int? er = effRanks.TryGetValue((r.ClubAddress, r.ClubId), out int foundE) ? foundE : null;
                int? delta = wr is { } wageRank ? wageRank - r.LeagueRank : null;
                var verdict = delta switch
                {
                    null => LeagueEfficiencyVerdict.Unknown,
                    var d when d >= deltaThreshold => LeagueEfficiencyVerdict.Overperformer,
                    var d when d <= -deltaThreshold => LeagueEfficiencyVerdict.Underperformer,
                    _ => LeagueEfficiencyVerdict.Balanced,
                };
                return r with
                {
                    WageRank = wr,
                    EfficiencyRank = er,
                    WageRankDelta = delta,
                    Verdict = verdict,
                };
            })
            .OrderBy(r => r.EfficiencyRank ?? int.MaxValue)
            .ThenBy(r => r.LeagueRank)
            .ToArray();

        var mostEfficient = finalized.FirstOrDefault(r => r.EfficiencyRank.HasValue);
        var bestOverperformer = finalized
            .Where(r => r.WageRankDelta is > 0)
            .OrderByDescending(r => r.WageRankDelta!.Value)
            .ThenBy(r => r.LeagueRank)
            .FirstOrDefault();
        var biggestUnderperformer = finalized
            .Where(r => r.WageRankDelta is < 0)
            .OrderBy(r => r.WageRankDelta!.Value)
            .ThenByDescending(r => r.LeagueRank)
            .FirstOrDefault();

        return new LeagueEfficiencyReport(finalized, mostEfficient, bestOverperformer, biggestUnderperformer);
    }

    static long? SafeRead(ClubFieldAccess access, ulong club, ClubField field)
    {
        try { return access.Read(club, field); }
        catch (MemoryAccessException) { return null; }
    }

    static int? SafeReadInt(ClubFieldAccess access, ulong club, ClubField field) =>
        SafeRead(access, club, field) is { } v ? (int)v : null;
}
