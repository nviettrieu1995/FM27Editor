using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    void NavigatePlayerSection(string key)
    {
        if (SectionHost.OwnedBy("player", this) && SectionHost.Navigate("player", PlayerGroupKey(key)) is { } body)
        {
            if (PlayerGroupKey(key) == "Information")
            {
                if (key == "Information") WorkspaceTabs.TrySelect(body, selected is { } player ? informationPage.GetValueOrDefault(player.Address) : 0);
                else WorkspaceTabs.TrySelectPath(body, InformationPath(key));
            }
            else WorkspaceTabs.TrySelect(body, key);
            return;
        }
        status.Text = Loc.T("This section can't be opened here. Pick it in the sidebar.", "Chưa mở được mục này. Chọn mục tương ứng ở thanh bên trái.");
    }
    Control ConceptPlayerHeader(PlayerRecord player, Control badges, Control commands, Control portrait)
    {
        var favorite = new FavoriteStar(player.Id); Grid.SetColumn(favorite, 1);
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, Children = {
            new TextBlock { Text = player.DisplayName, FontSize = 27, FontWeight = FontWeight.Bold, Foreground = UiKit.TextPrimary, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, favorite } };
        var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14 };
        identity.Children.Add(portrait);
        var text = new StackPanel { Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Children = { title, badges } };
        Grid.SetColumn(text, 1); identity.Children.Add(text);
        var facts = new WrapPanel { ItemSpacing = 10, LineSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        Control Fact(string name, string value, string? tip = null)
        {
            var fact = new StackPanel { Spacing = 6, Margin = new Thickness(6, 0), Children = {
                new TextBlock { Text = name, FontSize = 11, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = value, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, HorizontalAlignment = HorizontalAlignment.Center } } };
            if (tip is not null) ToolTip.SetTip(fact, tip);
            return fact;
        }
        int left = player.Attribute(PlayerAttribute.LeftFoot), right = player.Attribute(PlayerAttribute.RightFoot);
        facts.Children.Add(Fact(Loc.T("Height", "Chiều cao"), player.Height > 0 ? $"{player.Height} cm" : Loc.T("Unknown", "Chưa rõ")));
        facts.Children.Add(ConceptUi.Divider());
        facts.Children.Add(Fact(Loc.T("Preferred foot", "Chân thuận"), PreferredFoot(left, right), Loc.T($"Left foot {left} · Right foot {right} (1–20). \"Either\" when both are ≥ 15 and within 2 — the tool's own rule.", $"Chân trái {left} · Chân phải {right} (1–20). Tính là \"cả hai\" khi hai chân đều từ 15 trở lên và lệch nhau không quá 2 (quy ước của tool).")));
        facts.Children.Add(ConceptUi.Divider());
        facts.Children.Add(Fact(Loc.T("Personality", "Tính cách"), Loc.S(ScoutingMetrics.Personality(player).Name)));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 18, RowSpacing = 10 };
        grid.Children.Add(identity); Grid.SetColumn(commands, 1); grid.Children.Add(commands); grid.Children.Add(facts);
        bool? wideBefore = null;
        void Reflow(double width)
        {
            bool wide = width >= 1240;
            if (wide == wideBefore) return; wideBefore = wide;
            grid.ColumnDefinitions = new ColumnDefinitions(wide ? "*,Auto,Auto" : "*,Auto");
            Grid.SetColumn(facts, wide ? 2 : 0); Grid.SetRow(facts, wide ? 0 : 1); Grid.SetColumnSpan(facts, wide ? 1 : 2);
        }
        grid.SizeChanged += (_, _) => Reflow(grid.Bounds.Width); Reflow(900);
        return new Border { Background = ConceptUi.Surface("#1D152B", "#110D1B"), BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 12), Child = grid };
    }
    internal static string PreferredFoot(int left, int right) =>
        Math.Min(left, right) >= 15 && Math.Abs(left - right) <= 2 ? Loc.T("Either", "Cả hai") : left > right ? Loc.T("Left", "Trái") : right > left ? Loc.T("Right", "Phải") : Loc.T("Either", "Cả hai");

    internal static readonly (string Title, PlayerAttribute[] Attributes)[] HighlightGroups = [
        (Loc.T("Technical", "Kỹ thuật"), [.. Enum.GetValues<PlayerAttribute>().Where(a => a >= PlayerAttribute.Corners && a <= PlayerAttribute.Technique)]),
        (Loc.T("Mental", "Tinh thần"), [.. Enum.GetValues<PlayerAttribute>().Where(a => a >= PlayerAttribute.Aggression && a <= PlayerAttribute.WorkRate)]),
        (Loc.T("Physical", "Thể chất"), [.. Enum.GetValues<PlayerAttribute>().Where(a => a >= PlayerAttribute.Acceleration && a <= PlayerAttribute.Strength)]),
    ];
    /// <summary>The highest values of one group, ties kept in the game's attribute order.</summary>
    internal static IReadOnlyList<(PlayerAttribute Attribute, int Value)> TopAttributes(PlayerRecord player, PlayerAttribute[] group, int count = 6) =>
        group.Select(a => (Attribute: a, Value: player.Attribute(a))).OrderByDescending(a => a.Value).Take(count).ToArray();

    /// <summary>The attribute's label as the attributes page shows it.</summary>
    static string AttributeLabel(PlayerAttribute attribute) =>
        Loc.Attribute(PlayerFields.All.FirstOrDefault(f => f.Id == attribute.ToString())?.Label ?? PlayerChangeLabels.Words(attribute.ToString()));

    /// <summary>Opens the attributes page with the attribute's own input focused, so the overview never holds a second editor.</summary>
    void FocusAttribute(PlayerAttribute attribute)
    {
        NavigatePlayerSection("Attributes");
        string label = AttributeLabel(attribute);
        Dispatcher.UIThread.Post(() =>
        {
            if (bodyHost.Content is not Control root) return;
            var box = root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text == label)
                .Select(t => (t.Parent as Panel)?.Children.OfType<TextBox>().FirstOrDefault()).FirstOrDefault(b => b is not null);
            if (box is null) { status.Text = Loc.T($"Open the Abilities & Attributes tab to edit {label}.", $"Mở tab Năng lực & Chỉ số để sửa {label}."); return; }
            box.BringIntoView(); box.Focus(); box.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    static Control ValuePill(int value) => new Border { Width = 30, Height = 22, CornerRadius = new CornerRadius(5), Background = RatingFill(value),
        Child = new TextBlock { Text = value.ToString(Inv), FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = RatingFillText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };

    Control ConceptPlayerOverview(PlayerRecord player, PlayerDraft draft, Action editPersonal)
    {
        void Open(string key) => NavigatePlayerSection(key);
        void OpenInformation(int page) { informationPage[player.Address] = page; Open("Information"); }
        Button Action(string text, Action action, bool accent = false)
        {
            var button = new Button { Content = text, Padding = new Thickness(12, 6), MinHeight = 32 };
            if (accent) button.Classes.Add("accent");
            button.Click += (_, _) => action(); return button;
        }
        IReadOnlyDictionary<PlayerField, long> scalars = new Dictionary<PlayerField, long>();
        int injuries = -1, bans = -1;
        if (backend.State.Status == ConnectionStatus.Connected)
        {
            try { scalars = backend.Session.PlayerFields.ReadAll(player); } catch (Exception) { }
            try { injuries = backend.Session.ReadInjuries(player).Count; } catch (Exception) { }
            try { bans = backend.Session.ReadBans(player).Count; } catch (Exception) { }
        }
        long? Scalar(PlayerField field) => playerScalarDrafts.GetValueOrDefault(player.Address)?.TryGetValue(field, out var pending) == true
            ? pending.Value : scalars.TryGetValue(field, out long current) ? current : null;

        // Row 1: personal details · attribute highlights · match status.
        string Known(string value) => value.Length > 0 ? value : Loc.T("Unknown", "Chưa rõ");
        var personal = ConceptUi.EditableCard(Loc.T("Personal details", "Thông tin cá nhân"), ScreenLayout.Facts(new[] {
            (Loc.T("Nationality", "Quốc tịch"), Known(player.NationalityName)),
            (Loc.T("Date of birth", "Ngày sinh"), player.DateOfBirth is { } born ? DateSetting.Format(born) + (player.Age is { } age ? Loc.T($" ({age} yrs)", $" ({age} tuổi)") : "") : Loc.T("Unknown", "Chưa rõ")),
            (Loc.T("Current club", "CLB hiện tại"), Known(player.ClubName)),
            (Loc.T("Natural position", "Vị trí sở trường"), Known(player.PositionSummary)),
            (Loc.T("Wage/week · game units", "Lương/tuần · đơn vị trong game"), player.Contract is { } contract ? contract.Wage.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ")),
            (Loc.T("Contract until", "Hợp đồng đến"), player.Contract?.Expires is { } expires ? DateSetting.Format(expires) : Loc.T("Unknown", "Chưa rõ")),
        }), editPersonal);
        var highlights = new ContentControl();
        var allAttributes = Action(Loc.T("See all", "Xem tất cả"), () => OpenInformation(1));
        var highlightsCard = UiKit.Card(Loc.T("Key attributes", "Chỉ số nổi bật"), highlights, customTitle: new TextBlock { Text = Loc.T("Key attributes", "Chỉ số nổi bật"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary },
            rightHeader: allAttributes);
        var status = new ContentControl();
        var restore = new Button { Content = Loc.T("Restore fitness", "Hồi thể lực"), Padding = new Thickness(12, 6), MinHeight = 32 };
        restore.IsEnabled = backend.State.Status == ConnectionStatus.Connected && backend.Session.CanWrite
            && scalars.ContainsKey(PlayerField.Condition) && scalars.ContainsKey(PlayerField.MatchSharpness);
        ToolTip.SetTip(restore, Loc.T("Sets condition and match sharpness to full and fatigue to 0 in the draft. Press Apply to write.", "Đưa thể lực và độ nhạy bóng lên tối đa, độ mệt về 0 trong bản nháp. Bấm Áp dụng để ghi."));
        var statusBody = new StackPanel { Spacing = 12, Margin = new Thickness(12), Children = { status,
            new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { restore, Action(Loc.T("Details", "Chi tiết"), () => OpenInformation(3)) } } } };
        var statusCard = UiKit.Card(Loc.T("Match status", "Tình trạng thi đấu"), statusBody, customTitle: new TextBlock { Text = Loc.T("Match status", "Tình trạng thi đấu"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
        var top = new ConceptDashboard { EqualHeights = true, Children = { personal, highlightsCard, statusCard } };
        void Stretch(params Control[] cards)
        {
            foreach (var card in cards)
            {
                card.VerticalAlignment = VerticalAlignment.Stretch;
                if (card is Button { Content: Grid { Children: [Control inner, ..] } }) inner.VerticalAlignment = VerticalAlignment.Stretch;
            }
        }
        Stretch(personal, highlightsCard, statusCard);

        // Row 2: personality & reputation · role fit · notes.
        var personality = new ContentControl();
        var personalityCard = ConceptUi.EditableCard(Loc.T("Personality & Reputation", "Tính cách & Danh tiếng"), ScreenLayout.Inset(personality), () => OpenInformation(1));
        var position = new ComboBox { ItemsSource = Enum.GetValues<PlayerPosition>(), SelectedItem = Enum.GetValues<PlayerPosition>().OrderByDescending(player.Position).First(), MinWidth = 180 };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, MinWidth = 140 };
        ScreenLayout.ScoutPicker(position); ScreenLayout.ScoutPicker(style);
        var roles = new ContentControl();
        var roleCard = ConceptUi.Card(Loc.T("Best roles", "Vai trò hợp nhất"), new StackPanel { Spacing = 10, Margin = new Thickness(12), Children = {
            new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { position, style } }, roles,
            new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { Action(Loc.T("Roles & Styles", "Vai trò & Lối đá"), () => Open("Role Scores")), Action(Loc.S("Potential Scout"), () => Open("Potential Scout")), Action(Loc.T("Compare", "So sánh"), () => Open("Comparison")) } } } });
        string savedNote = "";
        if (player.Id is { } noteId)
        {
            try { savedNote = File.Exists(NotePath(noteId)) ? File.ReadAllText(NotePath(noteId)) : ""; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        string Note() => player.Id is { } id && noteDrafts.TryGetValue(id, out var pending) ? pending : savedNote;
        var noteText = new TextBlock { MaxHeight = 150, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 };
        var noteCount = new TextBlock { FontSize = 11, Foreground = UiKit.TextMuted, HorizontalAlignment = HorizontalAlignment.Right };
        string? shownNote = null;
        // Notes are edited on the Career tab; the card follows the draft without rebuilding the page.
        void ShowNote()
        {
            string note = Note();
            if (note == shownNote) return; shownNote = note;
            noteText.Text = note.Length > 0 ? note : Loc.T("Add a note about this player…", "Thêm ghi chú về cầu thủ…");
            noteText.Foreground = note.Length > 0 ? UiKit.TextPrimary : UiKit.TextMuted;
            noteCount.Text = Loc.T($"{note.Length:N0} characters · stored on this computer", $"{note.Length:N0} ký tự · lưu trên máy") + (player.Id is { } id && noteDrafts.ContainsKey(id) ? Loc.T(" · not applied", " · chưa áp dụng") : "");
        }
        ShowNote();
        var notesCard = ConceptUi.EditableCard(Loc.T("Notes", "Ghi chú"), ScreenLayout.Inset(new StackPanel { Spacing = 8, Children = { noteText, noteCount } }), () => Open("Notes"));
        var bottom = new AdaptiveColumns { MaximumColumns = 3, MinimumColumnWidth = 330, Gap = 14, Children = { personalityCard, roleCard, notesCard } };
        Stretch(personalityCard, roleCard, notesCard);
        var root = new StackPanel { Spacing = 14, Children = { top, bottom } };

        int lastRevision = -1; int lastScalarHash = -1;
        void Refresh(bool force = false)
        {
            var staged = playerScalarDrafts.GetValueOrDefault(player.Address);
            int scalarHash = staged?.Aggregate(0, (hash, p) => HashCode.Combine(hash, p.Key, p.Value.Value)) ?? 0;
            if (!force && lastRevision == draft.Revision && scalarHash == lastScalarHash) return;
            lastRevision = draft.Revision; lastScalarHash = scalarHash;
            var snapshot = draft.PreviewPlayer();

            var groups = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 14, Margin = new Thickness(12) };
            for (int g = 0; g < HighlightGroups.Length; g++)
            {
                var column = new StackPanel { Spacing = 7, Children = { new TextBlock { Text = HighlightGroups[g].Title, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, Margin = new Thickness(0, 0, 0, 2) } } };
                foreach (var (attribute, value) in TopAttributes(snapshot, HighlightGroups[g].Attributes))
                {
                    var target = attribute;
                    var edit = new Button { Content = AttributeRow(AttributeLabel(attribute), ValuePill(value)), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                        Padding = new Thickness(4, 1), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 0 };
                    ToolTip.SetTip(edit, Loc.T($"Edit {AttributeLabel(attribute)}", $"Sửa {AttributeLabel(attribute)}"));
                    edit.Click += (_, _) => FocusAttribute(target);
                    column.Children.Add(edit);
                }
                Grid.SetColumn(column, g); groups.Children.Add(column);
            }
            highlights.Content = groups;

            static double? Percent(long? value) => value is { } v ? v / 100.0 : null;
            var rings = new WrapPanel { ItemSpacing = 22, LineSpacing = 12, Children = {
                ConceptUi.Ring(Loc.T("Condition", "Thể lực"), Percent(Scalar(PlayerField.Condition)), "#4ADE80"),
                ConceptUi.Ring(Loc.T("Match sharpness", "Độ nhạy bóng"), Percent(Scalar(PlayerField.MatchSharpness)), "#C084FC") } };
            string Count(int count, string none) => count < 0 ? Loc.T("Couldn't read", "Chưa đọc được") : count == 0 ? none : Loc.T($"{count} item(s)", $"{count} mục");
            IBrush Tone(int count) => UiKit.Brush(count == 0 ? "#4ADE80" : count < 0 ? "#94A3B8" : "#F87171");
            var facts = new Grid { ColumnDefinitions = new ColumnDefinitions("150,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), RowSpacing = 8, ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Left };
            void Fact(int row, string label, string value, IBrush tone)
            {
                var name = new TextBlock { Text = label, FontSize = 12, Foreground = UiKit.TextMuted }; Grid.SetRow(name, row); facts.Children.Add(name);
                var text = new TextBlock { Text = value, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = tone }; Grid.SetRow(text, row); Grid.SetColumn(text, 1); facts.Children.Add(text);
            }
            Fact(0, Loc.T("Injury", "Chấn thương"), Count(injuries, Loc.T("None", "Không có")), Tone(injuries));
            Fact(1, Loc.T("Unavailable", "Không thể ra sân"), Count(bans, Loc.T("None", "Không có")), Tone(bans));
            Fact(2, Loc.T("Accumulated fatigue", "Độ mệt tích lũy"), Scalar(PlayerField.Jadedness) is { } jaded ? jaded.ToString("N0", Loc.FormatCulture) : Loc.T("Unknown", "Chưa rõ"), UiKit.TextPrimary);
            bool ready = injuries == 0 && bans == 0;
            status.Content = new StackPanel { Spacing = 12, Children = {
                new TextBlock { Text = ready ? Loc.T("● Fit to play", "● Sẵn sàng ra sân") : injuries < 0 || bans < 0 ? Loc.T("Status couldn't be read", "Chưa đọc được tình trạng") : Loc.T("● Restricted", "● Đang bị hạn chế ra sân"), FontSize = 13, FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.Brush(ready ? "#4ADE80" : injuries < 0 || bans < 0 ? "#94A3B8" : "#F87171") },
                new WrapPanel { ItemSpacing = 28, LineSpacing = 12, Children = { rings, facts } } } };

            var reputation = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), RowSpacing = 6, ColumnSpacing = 12 };
            foreach (var (row, label, value) in new[] { (0, "Home Reputation", snapshot.HomeReputation), (1, "Current Reputation", snapshot.CurrentReputation), (2, "World Reputation", snapshot.WorldReputation) })
            {
                var name = new TextBlock { Text = Loc.S(label), FontSize = 12, Foreground = UiKit.TextMuted }; Grid.SetRow(name, row); reputation.Children.Add(name);
                var number = new TextBlock { Text = value.ToString("N0", Loc.FormatCulture), FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary }; Grid.SetRow(number, row); Grid.SetColumn(number, 1); reputation.Children.Add(number);
            }
            var traits = new StackPanel { Spacing = 4 };
            foreach (var trait in new[] { PersonalityAttribute.Professionalism, PersonalityAttribute.Ambition, PersonalityAttribute.Pressure, PersonalityAttribute.Temperament })
            {
                int value = snapshot.PersonalityValue(trait);
                traits.Children.Add(AttributeRow(Loc.S(trait.ToString()), value is >= 1 and <= 20 ? ValuePill(value)
                    : new TextBlock { Text = "—", FontSize = 12.5, Foreground = UiKit.TextMuted, Width = 30, TextAlignment = TextAlignment.Center }));
            }
            personality.Content = new StackPanel { Spacing = 12, Children = {
                new TextBlock { Text = Loc.S(ScoutingMetrics.Personality(snapshot).Name), FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = UiKit.TextPrimary, TextWrapping = TextWrapping.Wrap },
                traits, reputation } };

            var selected = (PlayerPosition)position.SelectedItem!;
            var ratings = TacticalScout.RolesFor(selected).Select(r => (Role: r, Rating: TacticalScout.Rate(snapshot, r, selected, (TacticalStyle)style.SelectedItem!))).OrderByDescending(r => r.Rating.Score).Take(4).ToArray();
            var rows = new StackPanel { Spacing = 8 };
            foreach (var row in ratings)
            {
                var label = new TextBlock { Text = $"{WonderkidRoleGuide.Name(row.Role)} · {row.Role.Code}", FontSize = 12, Foreground = UiKit.TextSecondary, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                var score = new TextBlock { Text = $"{row.Rating.Score:0.0} {row.Rating.Grade}", FontSize = 14, FontWeight = FontWeight.Bold, Foreground = UiKit.Brush(row.Rating.Score >= 75 ? "#4ADE80" : "#EAB308"), VerticalAlignment = VerticalAlignment.Center };
                rows.Children.Add(UiKit.ActionRow(label, score));
            }
            rows.Children.Add(ScoutText(Loc.T("The tool's own estimate, not a chance of being picked.", "Điểm do tool tự ước tính, không phải khả năng được ra sân.")));
            var roleGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
            roleGrid.Children.Add(ConceptUi.FamiliarityPitch(snapshot.Positions, 110, 136));
            Grid.SetColumn(rows, 1); roleGrid.Children.Add(rows); roles.Content = roleGrid;
        }
        position.SelectionChanged += (_, _) => Refresh(true); style.SelectionChanged += (_, _) => Refresh(true);
        restore.Click += (_, _) =>
        {
            foreach (var d in SquadScalarDefinitions.Descriptors.Where(d => d.Field is PlayerField.Condition or PlayerField.MatchSharpness or PlayerField.Jadedness))
                if (scalars.TryGetValue(d.Field, out long before))
                    SetScalarDraft(player, d.Field, before, RestoredValue(d));
            Refresh(true);
            this.status.Text = Loc.T("Condition, match sharpness and fatigue are in the draft. Press Apply to write them to the game.", "Đã đưa thể lực, độ nhạy bóng và độ mệt vào bản nháp. Bấm Áp dụng để ghi vào game.");
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => { if (root.IsEffectivelyVisible) { Refresh(); ShowNote(); } };
        root.AttachedToVisualTree += (_, _) => timer.Start(); root.DetachedFromVisualTree += (_, _) => timer.Stop(); Refresh(true);
        return root;
    }
}
