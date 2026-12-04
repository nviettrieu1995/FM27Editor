using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

// Each write uses the original snapshot, so a game-side change to a pending field
// remains guarded even after another field has been saved and reloaded.
public sealed class PlayerDraft(PlayerRecord original)
{
    readonly Dictionary<FieldDescriptor<PlayerRecord>, int> changes = [];
    public PlayerRecord Original { get; } = original;
    public PlayerLegend? Legend { get; private set; }
    public (ulong Expected, ulong Value)? WonderkidTraits { get; private set; }
    bool generatedTraitDraft;
    public int Count => changes.Count + (Legend is null ? 0 : 1) + (WonderkidTraits is null ? 0 : 1);
    public int Revision { get; private set; }
    public int Value(FieldDescriptor<PlayerRecord> field) => changes.TryGetValue(field, out var value) ? value : DefaultValue(field);

    internal (byte[] Attributes, byte[] Positions) PreviewRatings()
    {
        if (Count == 0) return (Original.RawAttributes, Original.Positions);

        byte[] attributes = (byte[])Original.RawAttributes.Clone();
        byte[] positions = (byte[])Original.Positions.Clone();
        if (Legend is { } legend)
        {
            foreach (var (attribute, value) in legend.Attributes)
                if (value > 0) attributes[(int)attribute] = AttributeScaling.ToRaw(value, Original.AttributeScale);
            foreach (var (position, value) in legend.Positions)
                positions[(int)position] = (byte)value;
        }
        foreach (var (field, value) in changes)
        {
            if (field.Group == "Positions" && Enum.TryParse<PlayerPosition>(field.Id, out var position))
                positions[(int)position] = (byte)value;
            else if (field.Kind == FieldKind.Rating20 && field.Group != "Personality" && Enum.TryParse<PlayerAttribute>(field.Id, out var attribute))
                attributes[(int)attribute] = value == field.Read(Original)
                    ? Original.Raw(attribute)
                    : AttributeScaling.ToRaw(value, Original.AttributeScale);
        }
        return (attributes, positions);
    }

    internal int RecommendedAbility()
    {
        var (attributes, positions) = PreviewRatings();
        return RcaCalculator.Calculate(attributes, positions);
    }

    internal PlayerRecord PreviewPlayer()
    {
        var (attributes, positions) = PreviewRatings();
        return TacticalScout.Copy(Original, attributes, Value(PlayerFields.All.Single(f => f.Id == "CA")),
            WonderkidTraits?.Value, positions, Value(PlayerFields.All.Single(f => f.Id == "PA")), Original.AttributeScale);
    }

    public void SetLegend(PlayerLegend? legend)
    {
        Legend = legend;
        Revision++;
        // A legend brings its own preferred moves (bits 0-60); it replaces any random/manual trait draft.
        if (legend is not null && Original.PreferredMoveBits is { } current
            && ulong.TryParse(legend.SourcePreferredMoves.Replace("0x", "", StringComparison.OrdinalIgnoreCase), System.Globalization.NumberStyles.HexNumber, null, out var bits))
        {
            ulong desired = bits & PreferredMovesAccess.Editable;
            WonderkidTraits = desired == (current & PreferredMovesAccess.Editable) ? null : (current, desired);
            generatedTraitDraft = WonderkidTraits is not null;
        }
        else if (legend is null && generatedTraitDraft) { WonderkidTraits = null; generatedTraitDraft = false; }
        if (legend is null)
            foreach (var (field, value) in changes.ToArray())
                if (field.Read(Original) == value) changes.Remove(field);
    }

    int DefaultValue(FieldDescriptor<PlayerRecord> field)
    {
        if (Legend is not { } legend) return field.Read(Original);
        if (field.Id == "CA") return legend.CurrentAbility;
        if (field.Id == "PA") return legend.PotentialAbility;
        if (Enum.TryParse<PlayerAttribute>(field.Id, out var attribute) && legend.Attributes.TryGetValue(attribute, out int value) && value > 0)
            return value;
        if (Enum.TryParse<PersonalityAttribute>(field.Id, out var personality) && legend.Personality.TryGetValue(personality, out value))
            return value;
        if (Enum.TryParse<PlayerPosition>(field.Id, out var position) && legend.Positions.TryGetValue(position, out value))
            return value;
        return field.Read(Original);
    }

    public void Stage(FieldDescriptor<PlayerRecord> field, int value)
    {
        if (field.Write is null || value < field.Min || value > field.Max) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == DefaultValue(field)) changes.Remove(field); else changes[field] = value;
        Revision++;
    }

    public void StageWonderkid(WonderkidPlan plan, ulong? currentTraits)
    {
        if (Legend is not null) throw new InvalidOperationException("Clear the legend draft before making a wonderkid.");
        var snapshot = PreviewPlayer();
        if (plan.SourcePositions is { } source && (!source.SequenceEqual(snapshot.Positions)
            || plan.SourceLeftFoot != snapshot.Attribute(PlayerAttribute.LeftFoot)
            || plan.SourceRightFoot != snapshot.Attribute(PlayerAttribute.RightFoot)))
            throw new InvalidOperationException("Positions or feet changed. Generate a fresh wonderkid preview first.");
        var predictedRaw = (byte[])snapshot.RawAttributes.Clone();
        foreach (var a in RcaCalculator.AttributeOrder)
            if (plan.Attributes.TryGetValue(a, out int value)) predictedRaw[(int)a] = value == Original.Attribute(a)
                ? Original.Raw(a) : AttributeScaling.ToRaw(value, Original.AttributeScale);
        if (Math.Abs(RcaCalculator.Calculate(predictedRaw, snapshot.Positions) - plan.CurrentAbility) > 3)
            throw new InvalidOperationException("Preview no longer matches the draft RCA budget. Generate again using the original write basis.");
        var manualTraits = !generatedTraitDraft ? WonderkidTraits : null;
        WonderkidTraits = currentTraits is null ? manualTraits : null;
        generatedTraitDraft = false;
        foreach (var field in PlayerFields.All)
        {
            if (field.Id == "CA") Stage(field, plan.CurrentAbility);
            else if (field.Id == "PA") Stage(field, plan.PotentialAbility);
            else if (field.Group != "Personality" && Enum.TryParse<PlayerAttribute>(field.Id, out var a)
                && RcaCalculator.AttributeOrder.Contains(a) && plan.Attributes.TryGetValue(a, out int value))
                Stage(field, value);
        }
        if (currentTraits is { } current)
        {
            ulong desired = plan.PreferredMoves & PreferredMovesAccess.Editable;
            WonderkidTraits = desired == (current & PreferredMovesAccess.Editable) ? null : (current, desired);
            generatedTraitDraft = WonderkidTraits is not null;
        }
        Revision++;
    }

    public void StagePreferredMoves(ulong expected, ulong desired)
    {
        if ((desired & ~PreferredMovesAccess.Editable) != 0) throw new ArgumentOutOfRangeException(nameof(desired));
        ulong original = WonderkidTraits?.Expected ?? expected;
        WonderkidTraits = desired == (original & PreferredMovesAccess.Editable) ? null : (original, desired);
        generatedTraitDraft = false; Revision++;
    }

    public void SaveWonderkidTraits(PreferredMovesAccess access)
    {
        if (WonderkidTraits is not { } traits) return;
        access.Set(Original, traits.Expected, traits.Value);
        WonderkidTraits = null;
    }

    internal void SaveLegend(PlayerWriter writer)
    {
        var legend = Legend ?? throw new InvalidOperationException("Choose a legend first");
        var overrides = changes.Keys.Select(field => field.Id).ToHashSet(StringComparer.Ordinal);
        new PlayerLegendWriter(writer).Apply(Original, legend, staged =>
        {
            foreach (var (field, value) in changes)
                if (value != field.Read(Original)) field.Write!(staged, Original, value);
        }, overrides);
        Legend = null;
        changes.Clear();
    }

    public PlayerRecord Save(IEditService edits)
    {
        var latest = Original;
        foreach (var (field, value) in changes.ToArray())
        {
            latest = edits.Apply(Original, field, value);
            changes.Remove(field);
        }
        return latest;
    }
    public PlayerDraft Rebase(PlayerRecord fresh)
    {
        var rebased = new PlayerDraft(fresh);
        rebased.SetLegend(Legend);
        if (Legend is null && WonderkidTraits is { } traits && fresh.PreferredMoveBits is { } freshBits)
        {
            ulong desired = traits.Value & PreferredMovesAccess.Editable;
            rebased.WonderkidTraits = desired == (freshBits & PreferredMovesAccess.Editable) ? null : (freshBits, desired);
            rebased.generatedTraitDraft = rebased.WonderkidTraits is not null && generatedTraitDraft;
        }
        foreach (var (field, value) in changes) rebased.Stage(field, value);
        return rebased;
    }
}
