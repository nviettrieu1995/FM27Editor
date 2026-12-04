using System.Globalization;
using System.Text;

namespace Fm27Editor.Core.Players;

/// <summary>Selected tactical context and rating for a player scouting dossier export.</summary>
public sealed record ScoutingDossierRole(
    PlayerPosition Position,
    RoleDefinition Role,
    ScoutRating Rating,
    TacticalStyle Style = TacticalStyle.Balanced);

/// <summary>
/// Pure Markdown and RFC-4180 CSV exporters for individual player scouting dossiers and shortlist comparison matrices.
/// </summary>
public static class ScoutingReportExport
{
    static readonly Func<long, string> DefaultCurrency =
        v => $"£{v.ToString("N0", CultureInfo.InvariantCulture)}";

    static readonly Func<DateOnly, string> DefaultDate =
        d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string ExportPlayerDossierMarkdown(
        PlayerRecord player,
        ScoutingDossierRole? bestRole = null,
        DateOnly? today = null,
        Func<long, string>? formatCurrency = null,
        Func<DateOnly, string>? formatDate = null,
        string? notes = null,
        IReadOnlyList<string>? tags = null)
    {
        ArgumentNullException.ThrowIfNull(player);

        var inv = CultureInfo.InvariantCulture;
        var money = formatCurrency ?? DefaultCurrency;
        var dateFmt = formatDate ?? DefaultDate;

        DateOnly? effectiveDate = today ?? player.GameDate;
        int? age = effectiveDate is { } d ? player.AgeOn(d) : player.Age;

        var resolvedRole = bestRole ?? ResolveDefaultRole(player);
        var personality = ClassifyPersonality(player, age);

        var sb = new StringBuilder();
        sb.AppendLine($"# Scouting Dossier: {player.DisplayName}");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(player.FullName) &&
            !string.Equals(player.FullName, player.DisplayName, StringComparison.Ordinal))
        {
            sb.AppendLine($"- **Full Name:** {player.FullName}");
        }
        if (player.Id is { } id)
            sb.AppendLine($"- **Player ID:** {id.ToString(inv)}");
        sb.AppendLine($"- **Positions:** {(string.IsNullOrWhiteSpace(player.PositionSummary) ? "—" : player.PositionSummary)}");
        sb.AppendLine($"- **Age:** {(age is { } a ? a.ToString(inv) : "Unknown")}");
        sb.AppendLine($"- **Nationality:** {(string.IsNullOrWhiteSpace(player.NationalityName) ? "Unknown" : player.NationalityName)}");
        sb.AppendLine($"- **Club:** {(string.IsNullOrWhiteSpace(player.ClubName) ? "Free Agent" : player.ClubName)}");
        if (!string.IsNullOrWhiteSpace(player.DivisionName))
            sb.AppendLine($"- **Division:** {player.DivisionName}");
        if (player.Height > 0)
            sb.AppendLine($"- **Height:** {player.Height.ToString(inv)} cm");

        int leftFoot = player.Attribute(PlayerAttribute.LeftFoot);
        int rightFoot = player.Attribute(PlayerAttribute.RightFoot);
        string footLabel = Math.Min(leftFoot, rightFoot) >= 15 && Math.Abs(leftFoot - rightFoot) <= 2
            ? $"Either (L {leftFoot} / R {rightFoot})"
            : leftFoot > rightFoot ? $"Left (L {leftFoot} / R {rightFoot})" : $"Right (L {leftFoot} / R {rightFoot})";
        sb.AppendLine($"- **Preferred Foot:** {footLabel}");

        bool paKnown = player.PotentialAbility is >= 1 and <= 200;
        string paText = paKnown ? player.PotentialAbility.ToString(inv) : "?";
        string caPaLine = paKnown && player.PotentialAbility > player.CurrentAbility
            ? $"{player.CurrentAbility.ToString(inv)} / {paText} (+{(player.PotentialAbility - player.CurrentAbility).ToString(inv)} headroom)"
            : $"{player.CurrentAbility.ToString(inv)} / {paText}";
        sb.AppendLine($"- **CA / PA:** {caPaLine}");
        sb.AppendLine($"- **Personality:** {personality.Name}");
        sb.AppendLine();

        sb.AppendLine("## Valuation & Contract");
        sb.AppendLine();
        sb.AppendLine($"- **Asking Price:** {(player.DisplayAskingPrice is { } price ? money(price) : "Unknown")}");
        sb.AppendLine($"- **Weekly Wage:** {(player.Contract is { Wage: >= 0 } cw ? money(cw.Wage) + "/wk" : "Unknown")}");
        sb.AppendLine($"- **Contract Expiry:** {(player.Contract?.Expires is { } expires ? dateFmt(expires) : "Unknown")}");
        if (player.Contract?.Joined is { } joined)
            sb.AppendLine($"- **Joined Club:** {dateFmt(joined)}");
        sb.AppendLine();

        sb.AppendLine("## Tactical Role Assessment");
        sb.AppendLine();
        sb.AppendLine($"- **Evaluated Role:** {resolvedRole.Role.Name} (`{resolvedRole.Role.Code}`) — {resolvedRole.Position}");
        sb.AppendLine($"- **Tactical Style:** {resolvedRole.Style}");
        sb.AppendLine($"- **Fit Score:** {resolvedRole.Rating.Score.ToString("0.0", inv)} ({resolvedRole.Rating.Grade}) · Familiarity {resolvedRole.Rating.Familiarity.ToString(inv)}/20");
        sb.AppendLine();

        var topRoles = GetTopPlayableRoles(player, resolvedRole.Style, resolvedRole.Position);
        if (topRoles.Count > 0)
        {
            sb.AppendLine("### Top Playable Roles");
            sb.AppendLine();
            sb.AppendLine("| Role | Position | Fit Score | Grade | Familiarity |");
            sb.AppendLine("| :--- | :--- | ---: | :---: | ---: |");
            foreach (var item in topRoles)
            {
                sb.AppendLine(
                    $"| {MdCell($"{item.Role.Name} ({item.Role.Code})")} | {MdCell(item.Position.ToString())} | {item.Rating.Score.ToString("0.0", inv)} | {MdCell(item.Rating.Grade)} | {item.Rating.Familiarity.ToString(inv)}/20 |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Key Attributes");
        sb.AppendLine();
        sb.AppendLine("| Attribute | Tier | Value |");
        sb.AppendLine("| :--- | :--- | ---: |");
        foreach (var attr in resolvedRole.Role.Primary.Distinct())
            sb.AppendLine($"| {MdCell(attr.ToString())} | Primary | {player.Attribute(attr).ToString(inv)} |");
        foreach (var attr in resolvedRole.Role.Secondary.Distinct().Where(a => !resolvedRole.Role.Primary.Contains(a)))
            sb.AppendLine($"| {MdCell(attr.ToString())} | Secondary | {player.Attribute(attr).ToString(inv)} |");
        sb.AppendLine();

        var strengths = resolvedRole.Role.Primary
            .Where(a => player.Attribute(a) >= 15)
            .OrderByDescending(player.Attribute)
            .Select(a => $"{a}: {player.Attribute(a).ToString(inv)}")
            .Concat(resolvedRole.Rating.Reasons.Where(r => r.Contains("(+", StringComparison.Ordinal)))
            .ToArray();

        var weaknesses = resolvedRole.Role.Primary
            .Where(a => player.Attribute(a) < 11)
            .OrderBy(player.Attribute)
            .Select(a => $"{a}: {player.Attribute(a).ToString(inv)}")
            .Concat(resolvedRole.Rating.Risks)
            .ToArray();

        sb.AppendLine("## Strengths & Weaknesses");
        sb.AppendLine();
        sb.AppendLine("### Strengths");
        if (strengths.Length == 0)
            sb.AppendLine("- No primary role attributes ≥ 15.");
        else
            foreach (var s in strengths) sb.AppendLine($"- {s}");
        sb.AppendLine();

        sb.AppendLine("### Weaknesses / Risks");
        if (weaknesses.Length == 0)
            sb.AppendLine("- No primary role attributes < 11 or tactical trait risks.");
        else
            foreach (var w in weaknesses) sb.AppendLine($"- {w}");

        if (tags is { Count: > 0 } || !string.IsNullOrWhiteSpace(notes))
        {
            sb.AppendLine();
            sb.AppendLine("## Scouting Notes");
            sb.AppendLine();
            if (tags is { Count: > 0 })
                sb.AppendLine($"- **Tags:** {string.Join(", ", tags)}");
            if (!string.IsNullOrWhiteSpace(notes))
            {
                sb.AppendLine();
                sb.AppendLine(notes.Trim());
            }
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static string ExportMatrixCsv(
        ShortlistMatrixResult matrix,
        Func<long, string>? formatCurrency = null,
        Func<DateOnly, string>? formatDate = null)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        return ExportMatrixCsv(matrix.Players, formatCurrency, formatDate);
    }

    public static string ExportMatrixCsv(
        IReadOnlyList<ShortlistPlayerColumn> rows,
        Func<long, string>? formatCurrency = null,
        Func<DateOnly, string>? formatDate = null)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var inv = CultureInfo.InvariantCulture;
        var money = formatCurrency ?? DefaultCurrency;
        var dateFmt = formatDate ?? DefaultDate;

        var sb = new StringBuilder();
        sb.Append("ID,Name,Club,Position,Age,CA,PA,BestRole,SelectedRoleFit,Grade,PositionFit,WagePerWeek,AskingPrice,CaPer1kWage,ContractExpiry,Personality\r\n");

        foreach (var row in rows)
        {
            string[] fields =
            [
                row.Player.Id?.ToString(inv) ?? "",
                row.DisplayName,
                row.ClubName,
                row.PositionSummary,
                row.Age?.ToString(inv) ?? "",
                row.CurrentAbility.ToString(inv),
                row.PotentialAbility > 0 ? row.PotentialAbility.ToString(inv) : "",
                row.BestRole.Code,
                row.RoleFitScore.ToString("0.0", inv),
                row.RoleFitGrade,
                $"{row.PositionFamiliarity.ToString(inv)}/20",
                row.WagePerWeek is { } wage ? money(wage) : "",
                row.AskingPrice is { } price ? money(price) : "",
                row.CaPerThousandWage is { } eff ? eff.ToString("0.00", inv) : "",
                row.ContractExpires is { } exp ? dateFmt(exp) : "",
                row.Personality.Name,
            ];

            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(CsvEscape(fields[i]));
            }
            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    public static string ExportMatrixMarkdown(
        IReadOnlyList<ShortlistPlayerColumn> rows,
        string? title = null,
        Func<long, string>? formatCurrency = null,
        Func<DateOnly, string>? formatDate = null)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var sb = new StringBuilder();
        string heading = string.IsNullOrWhiteSpace(title) ? "Shortlist Comparison" : title.Trim();
        sb.AppendLine($"# {heading}");
        sb.AppendLine();
        AppendCandidateSummaryTable(sb, rows, formatCurrency ?? DefaultCurrency, formatDate ?? DefaultDate);
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static string ExportMatrixMarkdown(
        ShortlistMatrixResult matrix,
        string? title = null,
        Func<long, string>? formatCurrency = null,
        Func<DateOnly, string>? formatDate = null)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        var inv = CultureInfo.InvariantCulture;
        var money = formatCurrency ?? DefaultCurrency;
        var dateFmt = formatDate ?? DefaultDate;

        var sb = new StringBuilder();
        string heading = string.IsNullOrWhiteSpace(title) ? "Shortlist Comparison Matrix" : title.Trim();
        sb.AppendLine($"# {heading}");
        sb.AppendLine();
        sb.AppendLine($"- **Position:** {matrix.Position}");
        sb.AppendLine($"- **Role:** {matrix.Role.Name} (`{matrix.Role.Code}`)");
        sb.AppendLine($"- **Style:** {matrix.Style}");
        sb.AppendLine($"- **Candidates:** {matrix.Players.Count.ToString(inv)}");
        sb.AppendLine();

        sb.AppendLine("## Candidates");
        sb.AppendLine();
        AppendCandidateSummaryTable(sb, matrix.Players, money, dateFmt);

        if (matrix.Players.Count > 0 && matrix.Rows.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Side-by-Side Metrics");
            sb.AppendLine();

            sb.Append("| Metric |");
            foreach (var p in matrix.Players)
                sb.Append($" {MdCell(p.DisplayName)} |");
            sb.AppendLine();

            sb.Append("| :--- |");
            foreach (var _ in matrix.Players)
                sb.Append(" :---: |");
            sb.AppendLine();

            foreach (var row in matrix.Rows)
            {
                sb.Append($"| {MdCell(row.Label)} |");
                for (int i = 0; i < row.Cells.Count; i++)
                {
                    var cell = row.Cells[i];
                    string text = row.Key switch
                    {
                        "Wage" when cell.NumericValue is { } w => money((long)w) + "/wk",
                        "AskingPrice" when cell.NumericValue is { } ap => money((long)ap),
                        _ => cell.DisplayValue,
                    };
                    if (cell.IsBest) text = $"**{text}** ★";
                    sb.Append($" {MdCell(text)} |");
                }
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    static void AppendCandidateSummaryTable(
        StringBuilder sb,
        IReadOnlyList<ShortlistPlayerColumn> rows,
        Func<long, string> money,
        Func<DateOnly, string> dateFmt)
    {
        if (rows.Count == 0)
        {
            sb.AppendLine("_No players in shortlist._");
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine("| Player | Club | Pos | Age | CA / PA | Best Role | Fit | Wage/wk | Asking Price | Expiry | Personality |");
        sb.AppendLine("| :--- | :--- | :--- | ---: | :---: | :--- | ---: | ---: | ---: | :---: | :--- |");

        foreach (var row in rows)
        {
            string name = row.IsBestOverallFit ? $"**{MdCell(row.DisplayName)}** ★" : MdCell(row.DisplayName);
            string club = string.IsNullOrWhiteSpace(row.ClubName) ? "Free Agent" : MdCell(row.ClubName);
            string pos = string.IsNullOrWhiteSpace(row.PositionSummary) ? "—" : MdCell(row.PositionSummary);
            string age = row.Age?.ToString(inv) ?? "?";
            string caPa = row.PotentialAbility > 0
                ? $"{row.CurrentAbility.ToString(inv)} / {row.PotentialAbility.ToString(inv)}"
                : $"{row.CurrentAbility.ToString(inv)} / ?";
            string bestRole = MdCell(row.BestRole.Code);
            string fit = $"{row.RoleFitScore.ToString("0.0", inv)} ({MdCell(row.RoleFitGrade)})";
            string wage = row.WagePerWeek is { } w ? MdCell(money(w) + "/wk") : "—";
            string price = row.AskingPrice is { } ap ? MdCell(money(ap)) : "—";
            string expiry = row.ContractExpires is { } exp ? MdCell(dateFmt(exp)) : "—";
            string personality = MdCell(row.Personality.Name);

            sb.AppendLine($"| {name} | {club} | {pos} | {age} | {caPa} | {bestRole} | {fit} | {wage} | {price} | {expiry} | {personality} |");
        }
    }

    static ScoutingDossierRole ResolveDefaultRole(PlayerRecord player)
    {
        var pos = Enum.GetValues<PlayerPosition>()
            .OrderByDescending(player.Position)
            .First();
        var (role, rating) = TacticalScout.BestRoleFor(player, pos, TacticalStyle.Balanced);
        return new ScoutingDossierRole(pos, role, rating, TacticalStyle.Balanced);
    }

    static IReadOnlyList<ScoutingDossierRole> GetTopPlayableRoles(
        PlayerRecord player,
        TacticalStyle style,
        PlayerPosition fallback)
    {
        var positions = Enum.GetValues<PlayerPosition>()
            .Where(p => player.Position(p) >= 15)
            .DefaultIfEmpty(fallback)
            .Distinct();

        return positions
            .SelectMany(pos => TacticalScout.RolesFor(pos)
                .Select(role => new ScoutingDossierRole(pos, role, TacticalScout.Rate(player, role, pos, style), style)))
            .OrderByDescending(r => r.Rating.Score)
            .Take(5)
            .ToArray();
    }

    static PersonalityClassification ClassifyPersonality(PlayerRecord player, int? age)
    {
        if (player.Age is not null)
            return PersonalityClassifier.Classify(player);

        bool? regen = RegenIds.IsRegen(player);
        if (regen is null || age is not { } a || a < 0 ||
            player.Personality.Length < Enum.GetValues<PersonalityAttribute>().Length ||
            player.RawAttributes.Length <= (int)PlayerAttribute.Leadership)
        {
            return PersonalityClassifier.Describe(255);
        }

        return PersonalityClassifier.Classify(
            regen.Value,
            a,
            player.PersonalityValue(PersonalityAttribute.Ambition),
            player.PersonalityValue(PersonalityAttribute.Loyalty),
            player.PersonalityValue(PersonalityAttribute.Pressure),
            player.PersonalityValue(PersonalityAttribute.Professionalism),
            player.PersonalityValue(PersonalityAttribute.Sportsmanship),
            player.PersonalityValue(PersonalityAttribute.Temperament),
            player.Attribute(PlayerAttribute.Determination),
            player.Attribute(PlayerAttribute.Leadership));
    }

    static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value.IndexOfAny([',', '"', '\r', '\n']) < 0
            ? value
            : '"' + value.Replace("\"", "\"\"") + '"';
    }

    static string MdCell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        return value
            .Replace("\r\n", " ")
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace("|", "\\|");
    }
}
