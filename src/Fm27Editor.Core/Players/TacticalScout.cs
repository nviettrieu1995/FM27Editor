namespace Fm27Editor.Core.Players;

public enum TacticalStyle { Balanced, Possession, HighPress, CounterAttack }
public sealed record ScoutRating(double Score, string Grade, double RoleScore, int Familiarity,
    IReadOnlyList<string> Reasons, IReadOnlyList<string> Risks);
public sealed record PlayerMatch(PlayerRecord Player, double Similarity, double AbilityGap);

/// <summary>Explicit editor estimates using role weights, familiarity and selected tactical demands.</summary>
public static class TacticalScout
{
    public static IReadOnlyList<RoleDefinition> RolesFor(PlayerPosition position)
    {
        string[] prefixes = position switch
        {
            PlayerPosition.Goalkeeper => ["GK", "SK"],
            PlayerPosition.DefenderCentral => ["CD", "BPD", "NCB", "L", "WCB"],
            PlayerPosition.DefenderLeft or PlayerPosition.DefenderRight or PlayerPosition.WingBackLeft or PlayerPosition.WingBackRight => ["FB", "WB", "CWB", "IWB", "NFB"],
            PlayerPosition.Striker => ["AF", "P", "PF", "DLF", "CF", "TF", "TM", "FN", "F9", "T"],
            PlayerPosition.AttackingMidLeft or PlayerPosition.AttackingMidRight or PlayerPosition.MidfielderLeft or PlayerPosition.MidfielderRight => ["W", "IW", "IF", "WM", "DW", "WP", "WTM", "AP", "RMD"],
            PlayerPosition.DefensiveMidfielder => ["DM", "DLP", "BWM", "HB", "A", "RGA", "VOL", "RPM"],
            PlayerPosition.AttackingMidCentral => ["AM", "AP", "SS", "T", "EG"],
            _ => ["CM", "DLP", "BWM", "BBM", "AP", "MEZ", "CAR", "RPM"],
        };
        return RoleScores.All.Where(r => prefixes.Contains(r.Code.Split(' ')[0])).ToArray();
    }
    public static string Grade(double score) => score switch
    { >= 95 => "S+", >= 90 => "S", >= 85 => "A+", >= 75 => "A", >= 65 => "B", >= 55 => "C", >= 45 => "D", >= 35 => "E", _ => "F" };

    public static PlayerAttribute[] Demands(TacticalStyle style) => style switch
    {
        TacticalStyle.Possession => [PlayerAttribute.Passing, PlayerAttribute.FirstTouch, PlayerAttribute.Decisions, PlayerAttribute.Teamwork],
        TacticalStyle.HighPress => [PlayerAttribute.WorkRate, PlayerAttribute.Stamina, PlayerAttribute.Acceleration, PlayerAttribute.Teamwork],
        TacticalStyle.CounterAttack => [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Anticipation, PlayerAttribute.OffTheBall],
        _ => [PlayerAttribute.Decisions, PlayerAttribute.Teamwork, PlayerAttribute.Anticipation, PlayerAttribute.Composure],
    };

    public static ScoutRating Rate(PlayerRecord player, RoleDefinition role, PlayerPosition position, TacticalStyle style)
    {
        double roleScore = RoleScores.Evaluate(role, player);
        int familiar = player.Position(position);
        double tactical = Demands(style).Average(player.Attribute) * 5;
        double fit = (.8 * roleScore + .2 * tactical) * (.55 + .45 * Math.Clamp(familiar, 0, 20) / 20.0);
        var strengths = role.Primary.OrderByDescending(player.Attribute).Take(3).Select(a => $"{a} {player.Attribute(a)}").ToList();
        var risks = role.Primary.Where(a => player.Attribute(a) < 11).Take(3).Select(a => $"{a} {player.Attribute(a)} < 11").ToList();
        if (familiar < 15) risks.Add($"Position familiarity {familiar}/20; retraining required");
        ulong moves = player.PreferredMoveBits ?? 0;
        bool Trait(int b) => (moves & (1UL << b)) != 0;
        if (role.Primary.Contains(PlayerAttribute.Vision) && Trait(7)) { fit += 2; strengths.Add("Killer balls complement creative role (+2)"); }
        if (style == TacticalStyle.Possession && Trait(30)) { fit -= 3; risks.Add("Dwells on ball slows circulation (-3)"); }
        if (role.Group == RoleGroup.Defence && Trait(5)) { fit -= 3; risks.Add("Gets forward can leave defensive space (-3)"); }
        if (Trait(51) && Trait(52)) { fit -= 2; risks.Add("Conflicting dribbling traits (-2)"); }
        if (Trait(7) && Trait(25)) { fit -= 2; risks.Add("Conflicting through-ball traits (-2)"); }
        fit = Math.Clamp(fit, 0, 100);
        return new(fit, Grade(fit), roleScore, familiar, strengths, risks);
    }

    public static ScoutRating? Project(PlayerRecord player, RoleDefinition role, PlayerPosition position, TacticalStyle style)
    {
        if (player.PotentialAbility is < 1 or > 200 || player.PotentialAbility < player.CurrentAbility) return null;
        return Rate(ProjectPlayer(player), role, position, style);
    }

    public static PlayerRecord ProjectPlayer(PlayerRecord player)
    {
        if (player.PotentialAbility is < 1 or > 200) throw new ArgumentException("Resolved PA is unknown");
        if (player.PotentialAbility <= player.CurrentAbility) return player;
        if (RcaCalculator.Calculate(player) >= player.PotentialAbility)
            return Copy(player, (byte[])player.RawAttributes.Clone(), player.PotentialAbility, attributeScale: player.AttributeScale);
        // Preserve relative strengths; uniformly lift the profile until the RCA estimate approaches PA.
        var original = Enum.GetValues<PlayerAttribute>().ToDictionary(a => a, player.Attribute);
        var values = new Dictionary<PlayerAttribute, int>(original);
        var relevant = RcaCalculator.AttributeOrder.Where(a => player.Position(PlayerPosition.Goalkeeper) >= 15 || PlayerAttributeInfo.GroupOf(a) != AttributeGroup.Goalkeeping).ToArray();
        int baseline = RcaCalculator.Calculate(player);
        double increase = Math.Max(0, player.PotentialAbility - baseline) / 12.0;
        foreach (var a in relevant) values[a] = Math.Clamp((int)Math.Round(original[a] + increase), 1, 20);
        WonderkidGenerator.FitBudget(values, player.Positions, relevant, Math.Max(baseline, player.PotentialAbility), player);
        return Copy(player, WonderkidGenerator.Raw(values, player), player.PotentialAbility, attributeScale: player.AttributeScale);
    }

    public static PlayerRecord Copy(PlayerRecord p, byte[] raw, int ca, ulong? moves = null, byte[]? positions = null, int? pa = null, int attributeScale = 5) => new()
    {
        Address = p.Address, VtableRva = p.VtableRva, Id = p.Id, FirstName = p.FirstName, LastName = p.LastName, CommonName = p.CommonName,
        CurrentAbility = (short)ca, PotentialAbility = (short)(pa ?? p.PotentialAbility), Height = p.Height,
        HomeReputation = p.HomeReputation, CurrentReputation = p.CurrentReputation, WorldReputation = p.WorldReputation,
        RawAttributes = raw, AttributeScale = attributeScale, Positions = positions ?? p.Positions, Personality = p.Personality,
        PreferredMoveBits = moves ?? p.PreferredMoveBits, DateOfBirth = p.DateOfBirth, GameDate = p.GameDate,
        PlayingTeamAddress = p.PlayingTeamAddress, Contract = p.Contract,
        PersonIndex = p.PersonIndex, FullName = p.FullName, Gender = p.Gender,
        ContractTeamAddress = p.ContractTeamAddress, Nationality = p.Nationality, Division = p.Division,
        AskingPrice = p.AskingPrice, InternationalCaps = p.InternationalCaps, InternationalGoals = p.InternationalGoals,
        Ethnicity = p.Ethnicity, TreatedAsNonEuInItaly = p.TreatedAsNonEuInItaly, PendingContractAddress = p.PendingContractAddress,
    };

    public static double Similarity(PlayerRecord left, PlayerRecord right, RoleDefinition role)
    {
        var attrs = role.Primary.Concat(role.Secondary).Distinct().ToArray();
        double lm = attrs.Average(left.Attribute), rm = attrs.Average(right.Attribute);
        double difference = attrs.Average(a => Math.Abs((left.Attribute(a) - lm) - (right.Attribute(a) - rm)));
        return Math.Clamp(100 - difference * 10, 0, 100);
    }

    public static IReadOnlyList<PlayerMatch> Comparisons(PlayerRecord player, IEnumerable<PlayerRecord> candidates, RoleDefinition role, PlayerPosition position) =>
        candidates.Where(p => p.Address != player.Address && p.Position(position) >= 15)
            .Select(p => new PlayerMatch(p, Similarity(player, p, role), Math.Abs(p.CurrentAbility - player.CurrentAbility)))
            .OrderByDescending(p => p.Similarity - p.AbilityGap * .35).Take(5).ToArray();

    /// <summary>Picks the highest-scoring role at <paramref name="position"/> for <paramref name="player"/> under <paramref name="style"/>.</summary>
    public static (RoleDefinition Role, ScoutRating Rating) BestRoleFor(PlayerRecord player, PlayerPosition position, TacticalStyle style)
    {
        ArgumentNullException.ThrowIfNull(player);
        var roles = RolesFor(position);
        if (roles.Count == 0) roles = RoleScores.All;
        return roles
            .Select(role => (Role: role, Rating: Rate(player, role, position, style)))
            .OrderByDescending(x => x.Rating.Score)
            .ThenByDescending(x => x.Rating.RoleScore)
            .ThenBy(x => x.Role.Code, StringComparer.Ordinal)
            .First();
    }
}
