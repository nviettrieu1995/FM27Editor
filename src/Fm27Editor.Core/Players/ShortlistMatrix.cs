using System.Globalization;
using System.Runtime.CompilerServices;

namespace Fm27Editor.Core.Players;

public enum ShortlistMatrixRowKind
{
    Summary,
    PrimaryAttribute,
    SecondaryAttribute,
}

public sealed record ShortlistHeatmapCell(
    int PlayerIndex,
    double? NumericValue,
    string DisplayValue,
    bool IsBest,
    bool IsWorst,
    double NormalizedHeat);

public sealed record ShortlistMatrixRow(
    string Key,
    string Label,
    ShortlistMatrixRowKind Kind,
    PlayerAttribute? Attribute,
    bool HigherIsBetter,
    double? MinValue,
    double? MaxValue,
    IReadOnlyList<ShortlistHeatmapCell> Cells);

public sealed record ShortlistPlayerColumn(
    int Index,
    PlayerRecord Player,
    string DisplayName,
    string ClubName,
    string PositionSummary,
    int? Age,
    int CurrentAbility,
    int PotentialAbility,
    long? WagePerWeek,
    long? AskingPrice,
    DateOnly? ContractExpires,
    PersonalityClassification Personality,
    RoleDefinition BestRole,
    ScoutRating SelectedRating,
    double RoleFitScore,
    string RoleFitGrade,
    double? CaPerThousandWage,
    int PositionFamiliarity,
    bool IsBestOverallFit);

public sealed record ShortlistMatrixResult(
    PlayerPosition Position,
    RoleDefinition Role,
    TacticalStyle Style,
    IReadOnlyList<ShortlistPlayerColumn> Players,
    IReadOnlyList<ShortlistMatrixRow> Rows,
    int InputCount,
    bool WasTruncated)
{
    public IReadOnlyList<ShortlistMatrixRow> SummaryRows =>
        Rows.Where(r => r.Kind == ShortlistMatrixRowKind.Summary).ToArray();

    public IReadOnlyList<ShortlistMatrixRow> PrimaryAttributeRows =>
        Rows.Where(r => r.Kind == ShortlistMatrixRowKind.PrimaryAttribute).ToArray();

    public IReadOnlyList<ShortlistMatrixRow> SecondaryAttributeRows =>
        Rows.Where(r => r.Kind == ShortlistMatrixRowKind.SecondaryAttribute).ToArray();
}

/// <summary>
/// Pure multi-player shortlist comparison matrix builder (2–8 players side-by-side) with tactical fit,
/// financial efficiency, and per-row heatmap normalization / best-in-row markers.
/// </summary>
public static class ShortlistMatrix
{
    public const int MinPlayers = 2;
    public const int MaxPlayers = 8;

    public static ShortlistMatrixResult Build(
        IReadOnlyList<PlayerRecord> players,
        PlayerPosition? position = null,
        RoleDefinition? role = null,
        TacticalStyle style = TacticalStyle.Balanced)
    {
        ArgumentNullException.ThrowIfNull(players);

        var distinct = players
            .Where(p => p is not null)
            .DistinctBy(p => p.Address != 0 ? p.Address : (ulong)RuntimeHelpers.GetHashCode(p))
            .ToList();

        int inputCount = distinct.Count;
        bool wasTruncated = inputCount > MaxPlayers;
        var selected = distinct.Take(MaxPlayers).ToList();

        PlayerPosition resolvedPosition = position ?? InferPosition(selected);
        RoleDefinition resolvedRole = role ?? InferRole(selected, resolvedPosition, style);

        if (selected.Count == 0)
        {
            return new ShortlistMatrixResult(
                resolvedPosition,
                resolvedRole,
                style,
                [],
                [],
                inputCount,
                wasTruncated);
        }

        var draftColumns = new List<ShortlistPlayerColumn>(selected.Count);
        for (int i = 0; i < selected.Count; i++)
        {
            var p = selected[i];
            var best = TacticalScout.BestRoleFor(p, resolvedPosition, style);
            var rating = TacticalScout.Rate(p, resolvedRole, resolvedPosition, style);
            var personality = PersonalityClassifier.Classify(p);
            long? wage = p.Contract is { Wage: >= 0 } c ? c.Wage : null;
            long? askingPrice = p.DisplayAskingPrice;
            double? caPer1k = wage is > 0 ? p.CurrentAbility / (wage.Value / 1000.0) : null;

            draftColumns.Add(new ShortlistPlayerColumn(
                Index: i,
                Player: p,
                DisplayName: p.DisplayName,
                ClubName: p.ClubName,
                PositionSummary: p.PositionSummary,
                Age: p.Age,
                CurrentAbility: p.CurrentAbility,
                PotentialAbility: p.PotentialAbility,
                WagePerWeek: wage,
                AskingPrice: askingPrice,
                ContractExpires: p.Contract?.Expires,
                Personality: personality,
                BestRole: best.Role,
                SelectedRating: rating,
                RoleFitScore: rating.Score,
                RoleFitGrade: rating.Grade,
                CaPerThousandWage: caPer1k,
                PositionFamiliarity: p.Position(resolvedPosition),
                IsBestOverallFit: false));
        }

        double maxFit = draftColumns.Max(c => c.RoleFitScore);
        double minFit = draftColumns.Min(c => c.RoleFitScore);
        bool hasFitLeader = draftColumns.Count >= MinPlayers && maxFit - minFit > 1e-6;
        var columns = draftColumns
            .Select(c => hasFitLeader && Math.Abs(c.RoleFitScore - maxFit) <= 1e-6
                ? c with { IsBestOverallFit = true }
                : c)
            .ToArray();

        var inv = CultureInfo.InvariantCulture;
        var rows = new List<ShortlistMatrixRow>
        {
            BuildNumericRow(
                "RoleFit",
                "Role Fit",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: true,
                columns,
                c => c.RoleFitScore,
                c => $"{c.RoleFitScore.ToString("0.0", inv)} ({c.RoleFitGrade})"),
            BuildNumericRow(
                "CA",
                "CA",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: true,
                columns,
                c => c.CurrentAbility,
                c => c.CurrentAbility.ToString(inv)),
            BuildNumericRow(
                "PA",
                "PA",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: true,
                columns,
                c => c.PotentialAbility > 0 ? c.PotentialAbility : null,
                c => c.PotentialAbility > 0 ? c.PotentialAbility.ToString(inv) : "?"),
            BuildNumericRow(
                "Age",
                "Age",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: false,
                columns,
                c => c.Age,
                c => c.Age?.ToString(inv) ?? "?"),
            BuildNumericRow(
                "Familiarity",
                "Position Fit",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: true,
                columns,
                c => c.PositionFamiliarity,
                c => $"{c.PositionFamiliarity}/20"),
            BuildNumericRow(
                "Wage",
                "Wage/wk",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: false,
                columns,
                c => c.WagePerWeek,
                c => c.WagePerWeek is { } w ? w.ToString("N0", inv) : "—"),
            BuildNumericRow(
                "AskingPrice",
                "Asking Price",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: false,
                columns,
                c => c.AskingPrice,
                c => c.AskingPrice is { } ap ? ap.ToString("N0", inv) : "—"),
            BuildNumericRow(
                "CaPerWage",
                "CA / 1k Wage",
                ShortlistMatrixRowKind.Summary,
                attribute: null,
                higherIsBetter: true,
                columns,
                c => c.CaPerThousandWage,
                c => c.CaPerThousandWage is { } eff ? eff.ToString("0.00", inv) : "—"),
            BuildTextRow("Personality", "Personality", columns, c => c.Personality.Name),
            BuildTextRow("BestRole", "Best Role", columns, c => c.BestRole.Code),
        };

        var primarySet = new HashSet<PlayerAttribute>();
        foreach (var attr in resolvedRole.Primary)
        {
            if (!primarySet.Add(attr)) continue;
            var captured = attr;
            rows.Add(BuildNumericRow(
                $"Primary:{captured}",
                captured.ToString(),
                ShortlistMatrixRowKind.PrimaryAttribute,
                captured,
                higherIsBetter: true,
                columns,
                c => c.Player.Attribute(captured),
                c => c.Player.Attribute(captured).ToString(inv)));
        }

        var secondarySet = new HashSet<PlayerAttribute>();
        foreach (var attr in resolvedRole.Secondary)
        {
            if (primarySet.Contains(attr) || !secondarySet.Add(attr)) continue;
            var captured = attr;
            rows.Add(BuildNumericRow(
                $"Secondary:{captured}",
                captured.ToString(),
                ShortlistMatrixRowKind.SecondaryAttribute,
                captured,
                higherIsBetter: true,
                columns,
                c => c.Player.Attribute(captured),
                c => c.Player.Attribute(captured).ToString(inv)));
        }

        return new ShortlistMatrixResult(
            resolvedPosition,
            resolvedRole,
            style,
            columns,
            rows,
            inputCount,
            wasTruncated);
    }

    static PlayerPosition InferPosition(IReadOnlyList<PlayerRecord> selected)
    {
        if (selected.Count == 0) return PlayerPosition.Striker;
        return Enum.GetValues<PlayerPosition>()
            .OrderByDescending(pos => selected.Average(p => (double)p.Position(pos)))
            .ThenByDescending(pos => selected[0].Position(pos))
            .First();
    }

    static RoleDefinition InferRole(IReadOnlyList<PlayerRecord> selected, PlayerPosition position, TacticalStyle style)
    {
        var roles = TacticalScout.RolesFor(position);
        if (roles.Count == 0) roles = RoleScores.All;
        if (selected.Count == 0) return roles[0];

        return roles
            .Select(r => (
                Role: r,
                AvgScore: selected.Average(p => TacticalScout.Rate(p, r, position, style).Score),
                LeadScore: TacticalScout.Rate(selected[0], r, position, style).Score))
            .OrderByDescending(x => x.AvgScore)
            .ThenByDescending(x => x.LeadScore)
            .ThenBy(x => x.Role.Code, StringComparer.Ordinal)
            .First()
            .Role;
    }

    static ShortlistMatrixRow BuildNumericRow(
        string key,
        string label,
        ShortlistMatrixRowKind kind,
        PlayerAttribute? attribute,
        bool higherIsBetter,
        IReadOnlyList<ShortlistPlayerColumn> columns,
        Func<ShortlistPlayerColumn, double?> valueSelector,
        Func<ShortlistPlayerColumn, string> displaySelector)
    {
        var values = columns.Select(valueSelector).ToArray();
        var present = values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        double? min = present.Length > 0 ? present.Min() : null;
        double? max = present.Length > 0 ? present.Max() : null;
        bool hasVariance = present.Length >= 2 && max!.Value - min!.Value > 1e-9;

        var cells = new ShortlistHeatmapCell[columns.Count];
        for (int i = 0; i < columns.Count; i++)
        {
            double? v = values[i];
            bool isBest = false;
            bool isWorst = false;
            double heat = 0.5;

            if (v is { } val && hasVariance)
            {
                double span = max!.Value - min!.Value;
                if (higherIsBetter)
                {
                    isBest = Math.Abs(val - max.Value) <= 1e-9;
                    isWorst = Math.Abs(val - min.Value) <= 1e-9;
                    heat = Math.Clamp((val - min.Value) / span, 0.0, 1.0);
                }
                else
                {
                    isBest = Math.Abs(val - min.Value) <= 1e-9;
                    isWorst = Math.Abs(val - max.Value) <= 1e-9;
                    heat = Math.Clamp((max.Value - val) / span, 0.0, 1.0);
                }
            }

            cells[i] = new ShortlistHeatmapCell(
                columns[i].Index,
                v,
                displaySelector(columns[i]),
                isBest,
                isWorst,
                heat);
        }

        return new ShortlistMatrixRow(
            key,
            label,
            kind,
            attribute,
            higherIsBetter,
            min,
            max,
            cells);
    }

    static ShortlistMatrixRow BuildTextRow(
        string key,
        string label,
        IReadOnlyList<ShortlistPlayerColumn> columns,
        Func<ShortlistPlayerColumn, string> textSelector)
    {
        var cells = columns
            .Select(c => new ShortlistHeatmapCell(c.Index, null, textSelector(c), false, false, 0.5))
            .ToArray();
        return new ShortlistMatrixRow(
            key,
            label,
            ShortlistMatrixRowKind.Summary,
            Attribute: null,
            HigherIsBetter: true,
            MinValue: null,
            MaxValue: null,
            cells);
    }
}
