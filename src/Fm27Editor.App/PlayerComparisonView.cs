using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App;

/// <summary>FMRTE 27's Comparison tab: the two players' values side by side, grouped like FMRTE (Attributes, then Positions).</summary>
public static class PlayerComparison
{
    public sealed record Row(string Group, string Label, int Left, int Right, int Max);

    static readonly string[] AttributeGroups = ["Personality", "Reputation", "Ability", "Technical", "Mental", "Physical", "Goalkeeping", "Hidden"];

    /// <summary>Display order for the cards: ability (CA/PA) first, so the headline numbers are not buried under personality.</summary>
    internal static readonly string[] CardOrder = ["Ability", "Technical", "Mental", "Physical", "Personality", "Reputation", "Goalkeeping", "Hidden"];

    public static IReadOnlyList<Row> Attributes(PlayerRecord left, PlayerRecord right) => Rows(left, right, AttributeGroups);

    public static IReadOnlyList<Row> Positions(PlayerRecord left, PlayerRecord right) => Rows(left, right, ["Positions"]);

    static IReadOnlyList<Row> Rows(PlayerRecord left, PlayerRecord right, IEnumerable<string> groups) =>
        groups.SelectMany(g => PlayerFields.All.Where(f => f.Group == g).Select(f => new Row(g, f.Label, f.Read(left), f.Read(right), f.Max))).ToList();
}

public sealed partial class MainWindow
{
    ulong compareWith;

    static IBrush CompareLeft => AppTheme.Brush("#22D3EE");
    static IBrush CompareRight => AppTheme.Brush("#F59E0B");

    /// <summary>Radar axes in the style of FM's own comparison screen: each axis is the mean of a few attributes.</summary>
    internal static readonly (string En, string Vi, PlayerAttribute[] Attrs)[] RadarAxes =
    [
        ("Defending", "Phòng ngự", [PlayerAttribute.Marking, PlayerAttribute.Tackling, PlayerAttribute.Positioning, PlayerAttribute.Anticipation]),
        ("Physical", "Thể chất", [PlayerAttribute.Strength, PlayerAttribute.Stamina, PlayerAttribute.NaturalFitness, PlayerAttribute.Balance]),
        ("Speed", "Tốc độ", [PlayerAttribute.Pace, PlayerAttribute.Acceleration, PlayerAttribute.Agility]),
        ("Vision", "Tầm nhìn", [PlayerAttribute.Vision, PlayerAttribute.Passing, PlayerAttribute.Decisions]),
        ("Attacking", "Tấn công", [PlayerAttribute.Finishing, PlayerAttribute.OffTheBall, PlayerAttribute.Composure, PlayerAttribute.LongShots]),
        ("Technique", "Kỹ thuật", [PlayerAttribute.Technique, PlayerAttribute.Dribbling, PlayerAttribute.FirstTouch]),
        ("Aerial", "Không chiến", [PlayerAttribute.Heading, PlayerAttribute.JumpingReach, PlayerAttribute.Bravery]),
        ("Mental", "Tinh thần", [PlayerAttribute.Determination, PlayerAttribute.WorkRate, PlayerAttribute.Teamwork, PlayerAttribute.Concentration, PlayerAttribute.Leadership]),
    ];

    internal static int RadarValue(PlayerRecord p, PlayerAttribute[] attrs) => (int)Math.Round(attrs.Average(a => (double)p.Attribute(a)));

    Control ComparisonPanel(PlayerRecord player)
    {
        var panel = new StackPanel { Spacing = 10 };
        var others = rows.OfType<PlayerRecord>().ToList();
        var pick = new Button { MinWidth = 260, HorizontalContentAlignment = HorizontalAlignment.Left, Content = Loc.S("Choose player…") };
        pick.Click += async (_, _) =>
        {
            try
            {
                var choices = others.Where(p => p.Address != player.Address)
                    .Select(p => new RelationTarget($"{p.DisplayName} ({p.ClubName})", p.Address)).ToList();
                var chosen = await PickerDialog.Show<RelationTarget>(this, Loc.S("Compare with"), q => choices.Where(t => PickerSearch.Hit(q, t.Label)).Select(t => (t.Label, t)).ToList());
                if (chosen is null) return;
                compareWith = chosen.Address;
                RenderEditor();
            }
            catch (Exception ex) { status.Text = UserMessage.For(ex); }
        };

        if (others.FirstOrDefault(p => p.Address == compareWith) is not { } other || other.Address == player.Address)
        {
            panel.Children.Add(ScreenLayout.Heading(Loc.T("Compare players", "So sánh cầu thủ"), Loc.T("Pick a player to compare side by side.", "Chọn một cầu thủ để so sánh cạnh nhau.")));
            panel.Children.Add(pick);
            panel.Children.Add(ScreenLayout.Empty(Loc.T("No player picked to compare", "Chưa chọn cầu thủ để so"), Loc.T("Press Choose player above. Figures use the current data in the save.", "Bấm Chọn cầu thủ ở trên. Số liệu lấy từ save hiện tại.")));
            return panel;
        }
        pick.Content = other.DisplayName + "  ▾";

        panel.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10,
            Children = { CompareHeader(player, 0, null), CompareHeader(other, 1, pick) },
        });

        var attributeColumns = new AdaptiveColumns { MaximumColumns = 4, MinimumColumnWidth = 250, Gap = 12 };
        bool keepers = player.Position(PlayerPosition.Goalkeeper) >= 15 || other.Position(PlayerPosition.Goalkeeper) >= 15;
        foreach (var g in keepers ? new[] { AttributeGroup.Goalkeeping, AttributeGroup.Technical, AttributeGroup.Mental, AttributeGroup.Physical } : new[] { AttributeGroup.Technical, AttributeGroup.Mental, AttributeGroup.Physical })
        {
            var attrs = Enum.GetValues<PlayerAttribute>().Where(a => PlayerAttributeInfo.GroupOf(a) == g && a is not (PlayerAttribute.LeftFoot or PlayerAttribute.RightFoot))
                .OrderBy(a => Loc.Attribute(PlayerFields.All.Single(f => f.Id == a.ToString()).Label), StringComparer.CurrentCulture).ToList();
            var list = attrs.Select(a => (Loc.Attribute(PlayerFields.All.Single(f => f.Id == a.ToString()).Label), player.Attribute(a), other.Attribute(a), 20)).ToList();
            double l = attrs.Average(a => (double)player.Attribute(a)), r = attrs.Average(a => (double)other.Attribute(a));
            var col = CompareRows(Loc.S(g.ToString()), list);
            col.Children.Add(new Border { Height = 1, Background = UiKit.BorderSubtle, Margin = new Thickness(0, 6) });
            col.Children.Add(CompareRow(Loc.T("Average", "Trung bình"), (int)Math.Round(l), (int)Math.Round(r), 20, 0, bold: true));
            attributeColumns.Children.Add(col);
        }

        var extra = new AdaptiveColumns { MaximumColumns = 3, MinimumColumnWidth = 250, Gap = 12 };
        foreach (var (title, groups) in new[] { ("Positions", new[] { "Positions" }), ("Personality", new[] { "Personality" }), ("Hidden", new[] { "Hidden" }) })
        {
            var data = PlayerComparison.Attributes(player, other).Concat(PlayerComparison.Positions(player, other)).Where(x => groups.Contains(x.Group))
                .Select(x => (Loc.Attribute(x.Label), x.Left, x.Right, x.Max)).ToList();
            if (data.Count > 0) extra.Children.Add(CompareRows(Loc.S(title), data));
        }

        panel.Children.Add(UiKit.OptionTabs([
            (Loc.T("Overview", "Tổng quan"), CompareOverview(player, other)),
            (Loc.T("Attributes", "Chỉ số"), attributeColumns),
            (Loc.T("Positions & more", "Vị trí & Tính cách"), extra),
        ]));
        return panel;
    }

    Control CompareHeader(PlayerRecord p, int column, Control? picker)
    {
        bool right = column == 1;
        var align = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var accent = right ? CompareRight : CompareLeft;
        var info = new StackPanel { Spacing = 3, HorizontalAlignment = align };
        info.Children.Add(picker ?? new TextBlock { Text = p.DisplayName, FontSize = 18, FontWeight = FontWeight.Bold, HorizontalAlignment = align });
        info.Children.Add(new TextBlock { Text = $"{p.ClubName} · {p.NationalityName} · {Loc.F("{0} yrs", p.Age)}", Foreground = UiKit.TextSecondary, HorizontalAlignment = align });
        if (p.Contract is { } c)
            info.Children.Add(new TextBlock { Text = Loc.F("{0} p/w · {1}", Fm27Editor.Core.Settings.CurrencySetting.Format(c.Wage), DateSetting.Format(c.Expires)), Foreground = UiKit.TextMuted, HorizontalAlignment = align });
        Control Badge(string k, int v) => new Border
        {
            Background = UiKit.SurfaceAlt, BorderBrush = accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4), MinWidth = 64,
            Child = new StackPanel { Children = {
                new TextBlock { Text = k, FontSize = 11, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = v.ToString(Inv), FontSize = 20, FontWeight = FontWeight.Bold, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center } } },
        };
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { Badge("CA", p.CurrentAbility), Badge("PA", p.PotentialAbility) } };
        var dock = new DockPanel();
        DockPanel.SetDock(badges, right ? Dock.Left : Dock.Right);
        dock.Children.Add(badges);
        dock.Children.Add(info);
        var card = new Border
        {
            Background = UiKit.Surface, BorderBrush = UiKit.BorderSubtle, BorderThickness = right ? new Thickness(1, 1, 4, 1) : new Thickness(4, 1, 1, 1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Child = dock,
        };
        card.BorderBrush = accent;
        Grid.SetColumn(card, column);
        return card;
    }

    static string FootWord(int v) => v switch
    {
        >= 18 => Loc.T("Very strong", "Rất mạnh"), >= 15 => Loc.T("Strong", "Mạnh"), >= 12 => Loc.T("Fairly strong", "Khá mạnh"),
        >= 9 => Loc.T("Reasonable", "Tạm được"), >= 5 => Loc.T("Weak", "Yếu"), _ => Loc.T("Very weak", "Rất yếu"),
    };

    Control CompareOverview(PlayerRecord a, PlayerRecord b)
    {
        Control Facts(PlayerRecord p, bool right)
        {
            var s = new StackPanel { Spacing = 10, HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(4, 10) };
            var brush = right ? CompareRight : CompareLeft;
            void Fact(string k, string v)
            {
                s.Children.Add(new StackPanel { Spacing = 1, Children = {
                    new TextBlock { Text = k, Foreground = UiKit.TextSecondary, HorizontalAlignment = s.HorizontalAlignment },
                    new TextBlock { Text = v, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = brush, HorizontalAlignment = s.HorizontalAlignment } } });
            }
            Fact(Loc.T("Left foot", "Chân trái"), FootWord(p.Attribute(PlayerAttribute.LeftFoot)));
            Fact(Loc.T("Right foot", "Chân phải"), FootWord(p.Attribute(PlayerAttribute.RightFoot)));
            Fact(Loc.T("Height", "Chiều cao"), $"{p.Height} cm");
            Fact(Loc.T("Personality", "Tính cách"), Loc.S(ScoutingMetrics.Personality(p).Name));
            return s;
        }
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        var left = Facts(a, false); var radar = CompareRadar(a, b); var right = Facts(b, true);
        Grid.SetColumn(radar, 1); Grid.SetColumn(right, 2);
        grid.Children.Add(left); grid.Children.Add(radar); grid.Children.Add(right);
        return grid;
    }

    static Control CompareRadar(PlayerRecord a, PlayerRecord b)
    {
        const double size = 460, cx = size / 2, cy = size / 2, radius = 150;
        var canvas = new Canvas { Width = size, Height = size };
        int n = RadarAxes.Length;
        Point At(int i, double r) { double ang = -Math.PI / 2 + i * 2 * Math.PI / n; return new Point(cx + r * Math.Cos(ang), cy + r * Math.Sin(ang)); }
        foreach (double ring in new[] { 0.25, 0.5, 0.75, 1.0 })
            canvas.Children.Add(new Polygon { Points = Enumerable.Range(0, n).Select(i => At(i, radius * ring)).ToList(), Stroke = UiKit.BorderControl, StrokeThickness = 1, Fill = ring == 1.0 ? UiKit.SurfaceAlt : null });
        for (int i = 0; i < n; i++)
            canvas.Children.Add(new Line { StartPoint = new Point(cx, cy), EndPoint = At(i, radius), Stroke = UiKit.BorderSubtle, StrokeThickness = 1 });
        foreach (var (p, color, fill) in new[] { (b, "#F59E0B", "#2EF59E0B"), (a, "#22D3EE", "#2E22D3EE") })
        {
            var pts = Enumerable.Range(0, n).Select(i => At(i, radius * RadarValue(p, RadarAxes[i].Attrs) / 20.0)).ToList();
            canvas.Children.Add(new Polygon { Points = pts, Stroke = UiKit.Brush(color), StrokeThickness = 2, Fill = UiKit.Brush(fill) });
            foreach (var pt in pts)
            {
                var dot = new Ellipse { Width = 8, Height = 8, Fill = UiKit.Brush(color) };
                Canvas.SetLeft(dot, pt.X - 4); Canvas.SetTop(dot, pt.Y - 4); canvas.Children.Add(dot);
            }
        }
        for (int i = 0; i < n; i++)
        {
            var (en, vi, attrs) = RadarAxes[i];
            int va = RadarValue(a, attrs), vb = RadarValue(b, attrs);
            var label = new StackPanel { Width = 130, Spacing = 0, Children = {
                new TextBlock { Text = Loc.T(en, vi), FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Children = {
                    new TextBlock { Text = va.ToString(Inv), FontWeight = va > vb ? FontWeight.Bold : FontWeight.Normal, Foreground = CompareLeft, TextDecorations = va > vb ? TextDecorations.Underline : null },
                    new TextBlock { Text = vb.ToString(Inv), FontWeight = vb > va ? FontWeight.Bold : FontWeight.Normal, Foreground = CompareRight, TextDecorations = vb > va ? TextDecorations.Underline : null } } } } };
            var at = At(i, radius + 38);
            Canvas.SetLeft(label, at.X - 65); Canvas.SetTop(label, at.Y - 18);
            canvas.Children.Add(label);
        }
        return canvas;
    }

    StackPanel CompareRows(string title, IReadOnlyList<(string Label, int Left, int Right, int Max)> data)
    {
        var col = new StackPanel { Spacing = 0 };
        col.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextMuted, Margin = new Thickness(6, 0, 0, 6) });
        int i = 0;
        foreach (var (label, l, r, max) in data) col.Children.Add(CompareRow(label, l, r, max, i++));
        return col;
    }

    /// <summary>Label, left value box, a bar that grows from the centre towards the better player, right value box.</summary>
    static Control CompareRow(string label, int l, int r, int max, int index, bool bold = false)
    {
        Control Box(int v, bool better, IBrush accent) => new Border
        {
            Width = 34, Height = 24, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            BorderBrush = better ? accent : UiKit.BorderControl, Background = UiKit.SurfaceInput,
            Child = new TextBlock { Text = v.ToString(Inv), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = better ? FontWeight.Bold : FontWeight.Normal, Foreground = better ? accent : UiKit.TextPrimary },
        };
        const double half = 34;
        double share = max <= 0 ? 0 : Math.Min(1, Math.Abs(l - r) / (double)Math.Max(1, max / 2));
        var track = new Grid { Width = half * 2, Height = 8, VerticalAlignment = VerticalAlignment.Center, ColumnDefinitions = new ColumnDefinitions("*,*") };
        track.Children.Add(new Border { Background = UiKit.SurfaceAlt, CornerRadius = new CornerRadius(4), [Grid.ColumnSpanProperty] = 2 });
        if (l != r)
        {
            var fill = new Border { Width = Math.Max(3, share * half), Background = l > r ? CompareLeft : CompareRight, CornerRadius = new CornerRadius(2), HorizontalAlignment = l > r ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            Grid.SetColumn(fill, l > r ? 0 : 1);
            track.Children.Add(fill);
        }
        track.Children.Add(new Border { Width = 2, Background = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center, [Grid.ColumnSpanProperty] = 2 });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 8, MinHeight = 30 };
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        ToolTip.SetTip(text, label);
        Control[] cells = [text, Box(l, l > r, CompareLeft), track, Box(r, r > l, CompareRight)];
        for (int c = 0; c < cells.Length; c++) { Grid.SetColumn(cells[c], c); grid.Children.Add(cells[c]); }
        return new Border { Background = index % 2 == 1 ? UiKit.SurfaceZebra : Brushes.Transparent, Padding = new Thickness(8, 2), Child = grid };
    }
}
