using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Styling;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Offsets;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    /// <summary>FM27's tactics folder (Documents may be redirected to OneDrive); null when it doesn't exist.</summary>
    static string? FmTacticsFolder()
    {
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dir = Path.Combine(docs, "Sports Interactive", "Football Manager 27", "tactics");
        return Directory.Exists(dir) ? dir : null;
    }
    /// <summary>Opens FM27's tactics folder for a .fmf file and guesses its formation from the file name (the payload is not decoded).</summary>
    async Task<(ScoutFormation? Formation, string Message)?> PickFmfTacticAsync(Control owner)
    {
        var provider = TopLevel.GetTopLevel(owner)?.StorageProvider ?? StorageProvider;
        var options = new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = Loc.T("Load FM tactic", "Tải chiến thuật FM"), AllowMultiple = false,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("FM tactic") { Patterns = ["*.fmf"] }],
        };
        if (FmTacticsFolder() is { } dir) options.SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(new Uri(dir));
        var files = await provider.OpenFilePickerAsync(options);
        if (files.Count == 0) return null;
        string fileName = files[0].Name, stem = Path.GetFileNameWithoutExtension(fileName);
        var found = ScoutFormations.FromFileName(fileName);
        return (found, found is not null
            ? Loc.T($"Loaded \"{stem}\": formation {found.Name} (read from the file name). Roles inside .fmf can't be decoded yet, so default roles are used.",
                    $"Đã tải \"{stem}\": sơ đồ {found.Name} (đọc từ tên file). Vai trò trong file .fmf chưa giải mã được nên tạm dùng vai trò mặc định.")
            : Loc.T($"\"{fileName}\": no supported formation in the file name. Pick the formation manually.",
                    $"\"{fileName}\": tên file không có sơ đồ được hỗ trợ. Hãy chọn sơ đồ bằng tay."));
    }

    sealed record ScoutCandidate(PlayerRecord Player, ScoutRating Rating, string Name, string Club, string Pos, string Grade, string Score, string CA, string PA, string Age);
    sealed record ScoutClub(string Name, PlayerRecord Representative) { public override string ToString() => Name; }

    static Control AttributeChip(PlayerAttribute attribute, PlayerRecord? player)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = UiTokens.SpaceXs, Children = {
            new TextBlock { Text = AttributeLabel(attribute), FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center } } };
        if (player is not null)
        {
            int value = player.Attribute(attribute);
            panel.Children.Add(new Border { Width = 28, Height = 20, CornerRadius = new CornerRadius(4), Background = RatingFill(value),
                Child = new TextBlock { Text = value.ToString(Inv), FontSize = UiTokens.FontBody, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = RatingFillText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
        }
        return new Border { BorderBrush = UiKit.BorderSubtle, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(UiTokens.SpaceSm, UiTokens.SpaceXs), Child = panel };
    }

    /// <summary>Role demands in three tiers; with a candidate, each shows his value.</summary>
    static Control RoleRequirements(RoleDefinition role, TacticalStyle style, PlayerRecord? candidate)
    {
        Control Chips(IEnumerable<PlayerAttribute> attributes)
        {
            var wrap = new WrapPanel { ItemSpacing = UiTokens.SpaceXs, LineSpacing = UiTokens.SpaceXs };
            foreach (var a in attributes) wrap.Children.Add(AttributeChip(a, candidate));
            return wrap;
        }
        Control Tier(string title, IEnumerable<PlayerAttribute> attributes) => new StackPanel { Spacing = UiTokens.SpaceSm, Children = {
            new TextBlock { Text = title, FontSize = UiTokens.FontBody, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.TextMuted },
            Chips(attributes) } };
        var panel = new StackPanel { Spacing = UiTokens.SpaceMd, Children = {
            new TextBlock { Text = $"{WonderkidRoleGuide.Name(role)} · {role.Code}", FontSize = UiTokens.FontSection, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = UiKit.TextPrimary },
            Tier(Loc.T("Key attributes", "Chỉ số chính"), role.Primary), Tier(Loc.T("Secondary attributes", "Chỉ số phụ"), role.Secondary.Except(role.Primary)), Tier(Loc.T($"Style · {StyleName(style)}", $"Lối đá · {StyleName(style)}"), TacticalScout.Demands(style)) } };
        return panel;
    }

    /// <summary>Candidate verdict: name and grade first, then strengths and cautions side by side.</summary>
    static Control CandidateAnalysis(PlayerRecord player, ScoutRating rating, RoleDefinition role)
    {
        Control List(string title, string tone, IEnumerable<string> items, string none)
        {
            var list = new StackPanel { Spacing = UiTokens.SpaceXs, Children = { new TextBlock { Text = title, FontSize = UiTokens.FontControl, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.Brush(tone) } } };
            foreach (var item in items.DefaultIfEmpty(none)) list.Children.Add(new TextBlock { Text = "• " + item, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            return new Border { BorderBrush = UiKit.Brush(tone), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceXs), Child = list };
        }
        var strong = role.Primary.Concat(role.Secondary).Distinct().Where(a => player.Attribute(a) >= 15).OrderByDescending(player.Attribute).Take(6)
            .Select(a => $"{AttributeLabel(a)} {player.Attribute(a)}").Concat(rating.Reasons.Where(r => r.Contains("(+")));
        var weak = role.Primary.Where(a => player.Attribute(a) < 11).OrderBy(player.Attribute).Select(a => $"{AttributeLabel(a)} {player.Attribute(a)}")
            .Concat(rating.Familiarity < 15 ? [Loc.T($"Position familiarity {rating.Familiarity}/20 · needs retraining", $"Độ quen vị trí {rating.Familiarity}/20 · cần tập lại")] : [])
            .Concat(rating.Risks.Where(r => r.Contains("(-")));
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel { Spacing = UiTokens.SpaceXs, Children = {
            new TextBlock { Text = player.DisplayName, FontSize = 17, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = UiKit.TextPrimary },
            new TextBlock { Text = $"{player.ClubName} · {Loc.F(Loc.T("{0} yrs", "{0} tuổi"), player.Age?.ToString() ?? "?")} · CA {player.CurrentAbility} / PA {(player.PotentialAbility > 0 ? player.PotentialAbility.ToString() : "?")}", FontSize = UiTokens.FontBody, Foreground = UiKit.TextMuted } } });
        var grade = new TextBlock { Text = $"{rating.Score:0.0} · {rating.Grade}", FontSize = 22, FontWeight = Avalonia.Media.FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = UiKit.Brush(rating.Score >= 75 ? "#4ADE80" : rating.Score >= 55 ? "#FACC15" : "#F87171") };
        Grid.SetColumn(grade, 1); header.Children.Add(grade);
        return new StackPanel { Spacing = UiTokens.SpaceMd, Children = { header,
            new AdaptiveColumns { MaximumColumns = 2, MinimumColumnWidth = 220, Gap = UiTokens.SpaceMd, Children = {
                List(Loc.T("Strengths", "Điểm mạnh"), "#4ADE80", strong, Loc.T("No standout attributes for this role yet.", "Chưa có chỉ số nổi bật cho vai trò này.")),
                List(Loc.T("Watch out", "Cần lưu ý"), "#FACC15", weak, Loc.T("No notable weakness by the tool's thresholds.", "Không có điểm yếu đáng kể theo ngưỡng của tool.")) } } } };
    }

    Control SquadBuilderPanel(PlayerRecord? anchor)
    {
        var root = new StackPanel { Spacing = UiTokens.SpaceMd, Margin = new Thickness(UiTokens.SpaceMd) };
        root.Styles.Add(new Style(x => x.OfType<ComboBox>()) { Setters = {
            new Setter(ComboBox.HeightProperty, UiTokens.ControlCompact), new Setter(ComboBox.MinHeightProperty, UiTokens.ControlCompact),
            new Setter(ComboBox.FontSizeProperty, UiTokens.FontControl), new Setter(ComboBox.CornerRadiusProperty, new CornerRadius(6)) } });
        root.Styles.Add(new Style(x => x.OfType<Button>()) { Setters = {
            new Setter(Button.HeightProperty, UiTokens.ControlCompact), new Setter(Button.MinHeightProperty, UiTokens.ControlCompact),
            new Setter(Button.FontSizeProperty, UiTokens.FontControl), new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            new Setter(Button.MarginProperty, new Thickness(0, 0, UiTokens.SpaceSm, UiTokens.SpaceXs)) } });
        root.Children.Add(ScreenLayout.Heading("Squad Builder", Loc.T("Pick a reference tactic, click a position on the pitch, then compare candidates from the save.", "Chọn chiến thuật tham khảo, bấm một vị trí trên sân rồi so các ứng viên trong save.")));
        root.Children.Add(QuickGuide("squad-builder", Loc.T("How to use Squad Builder", "Cách dùng Xếp đội hình"),
            Loc.T("Load your FM tactic (.fmf) or pick a formation and style by hand.", "Tải chiến thuật FM (.fmf) của bạn, hoặc tự chọn sơ đồ và lối đá."),
            Loc.T("Optional: press My team (or type a club) to work with that squad. Skip it to pick freely from every player in the save.", "Không bắt buộc: bấm Đội của tôi (hoặc gõ tên CLB) để dùng cầu thủ của đội đó. Bỏ qua bước này nếu muốn chọn tự do từ mọi cầu thủ trong save."),
            Loc.T("Click a position to see the best candidates (pool: All loaded data = any player). With a team chosen, Auto-pick builds its strongest XI.", "Bấm một vị trí để xem ứng viên phù hợp (Nguồn ứng viên: Toàn bộ dữ liệu đã tải = mọi cầu thủ). Nếu đã chọn đội, bấm Tự xếp để có đội hình mạnh nhất."),
            Loc.T("Pick a candidate, read the analysis, then Put in position to try them.", "Chọn ứng viên, xem phân tích rồi bấm Xếp vào vị trí để thử.")));
        var settings = new StackPanel { Spacing = UiTokens.SpaceSm };
        var workspace = new Grid { Name = "ScoutWorkspace", ColumnDefinitions = new ColumnDefinitions("240,*"), ColumnSpacing = UiTokens.SpaceMd, RowSpacing = UiTokens.SpaceMd };
        var settingsCard = ConceptUi.Card(Loc.T("Squad setup", "Thiết lập đội hình"), ScreenLayout.Inset(settings));
        settingsCard.VerticalAlignment = VerticalAlignment.Top;
        workspace.Children.Add(settingsCard); root.Children.Add(workspace);
        var all = ScoutPlayers()
            .Where(p => anchor is null ? p.Gender != Gender.Women : p.Gender == anchor.Gender).ToArray();
        var clubs = all.Where(p => p.Club is not null).GroupBy(p => p.Club!.Address)
            .Select(g => new ScoutClub(g.First().ClubName, g.First())).OrderBy(c => c.Name).ToArray();
        ScoutClub? selectedClub = anchor?.Club is { } initialClub ? clubs.FirstOrDefault(c => c.Representative.Club?.Address == initialClub.Address) : null;
        var mine = new Button { Content = Loc.T("My team", "Đội của tôi") };
        var clearClub = new Button { Content = Loc.T("Clear club", "Bỏ chọn CLB"), IsEnabled = selectedClub is not null || anchor is not null };
        var source = new ComboBox { ItemsSource = new[] { Loc.T("Custom", "Tùy chỉnh"), Loc.T("Tactics in save", "Chiến thuật trong save"), Loc.T("Community library", "Thư viện cộng đồng") }, SelectedIndex = 0, Width = 160 };
        var clubSearch = new AutoCompleteBox { ItemsSource = clubs, Watermark = Loc.T("Type a club name…", "Gõ tên CLB…"), FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 1,
            Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontControl,
            HorizontalAlignment = HorizontalAlignment.Stretch, Text = selectedClub?.Name ?? "" };
        var formation = new ComboBox { ItemsSource = ScoutFormations.All.Select(f => f.Name).ToArray(), SelectedIndex = 0, Width = 120 };
        var style = new ComboBox { ItemsSource = Enum.GetValues<TacticalStyle>(), SelectedItem = TacticalStyle.Balanced, Width = 150 };
        var scope = new ComboBox { ItemsSource = new[] { Loc.T("Current squad", "Đội hiện tại"), Loc.T("Youth ≤21", "Đội trẻ ≤21"), Loc.T("All loaded data", "Toàn bộ dữ liệu đã tải") }, SelectedIndex = 2, Width = 190 };
        var roles = new ComboBox { Width = 150 };
        roles.Width = 240; ScreenLayout.ScoutPicker(roles); ScreenLayout.ScoutPicker(style);
        foreach (var picker in new[] { source, formation, style, scope, roles }) { picker.Width = double.NaN; picker.MinWidth = 0; picker.MaxWidth = double.PositiveInfinity; picker.HorizontalAlignment = HorizontalAlignment.Stretch; }
        var cancel = new Button { Content = Loc.T("Stop search", "Hủy tìm"), IsEnabled = false };
        var loadTactic = new Button { Content = Loc.T("Load tactic (.fmf)…", "Tải chiến thuật (.fmf)…") };
        var loadStatus = ScoutText(""); loadStatus.IsVisible = false;
        loadTactic.Click += async (_, _) =>
        {
            try
            {
                if (await PickFmfTacticAsync(loadTactic) is not { } picked) return;
                if (picked.Formation is not null) formation.SelectedItem = picked.Formation.Name;
                loadStatus.IsVisible = true; loadStatus.Text = picked.Message;
            }
            catch (Exception ex) { loadStatus.IsVisible = true; loadStatus.Text = UserMessage.For(ex); }
        };
        var provenance = ScoutText(Loc.T("Formation/roles and next opponent: no verified reader yet. Click a position to scout; lineup changes here are only a simulation.", "Sơ đồ/vai trò và đối thủ sắp tới: chưa đọc được chắc chắn từ game. Bấm vị trí để tìm người; đổi đội hình ở đây chỉ là mô phỏng."));
        var live = ScoutText(""); live.IsVisible = false;
        bool liveAllowed = true;
        live.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) live.IsVisible = liveAllowed && !string.IsNullOrWhiteSpace(live.Text); };
        var read = new Button { Content = Loc.T("Read tactic instructions from the game", "Đọc chỉ đạo chiến thuật từ game") };
        int tacticsVersion = 0;
        var managedTeams = new Dictionary<ulong, ulong>();
        async Task<bool> ReadTacticsAsync()
        {
            int request = ++tacticsVersion;
            read.IsEnabled = false;
            try
            {
                if (anchor is null) { live.Text = Loc.T("Pick a club or press My team first.", "Chọn CLB hoặc bấm Đội của tôi trước."); return false; }
                ulong? clubAddress = anchor.Club?.Address;
                var teams = all.Where(p => clubAddress is not null && p.Club?.Address == clubAddress).Select(p => p.PlayingTeamAddress ?? 0)
                    .Prepend(anchor.PlayingTeamAddress ?? 0).Where(t => t != 0).Distinct().Take(12).ToArray();
                if (clubAddress is { } address && managedTeams.TryGetValue(address, out ulong firstTeam)) teams = teams.Prepend(firstTeam).Distinct().ToArray();
                var session = backend.Session;
                var options = await Task.Run(() =>
                {
                    var reader = new TeamTacticalUnderstanding(session.Memory, session.Profile, session.Game.ModuleBase);
                    foreach (ulong team in teams) if (reader.TacticOptions(team) is { } found) return found;
                    return null;
                });
                if (request != tacticsVersion || anchor?.Club?.Address != clubAddress || !ReferenceEquals(backend.Data?.Session, session)) return false;
                if (options is null)
                {
                    live.Text = Loc.T("Couldn't read the human manager's tactics for this team.", "Không đọc được chiến thuật của HLV người chơi ở đội này.");
                    return false;
                }
                live.Text = Loc.T("Tactic slots saved in the game (active slot not identified yet):\n", "Các ô chiến thuật lưu trong game (chưa biết ô nào đang dùng):\n") + string.Join("\n", options.Select((o, i) => Loc.T(
                    $"#{i + 1}: Passing {o[0]}, Build up {o[1]}, Chance {o[2]}, Shape {o[3]}, Line {o[4]}, Press {o[5]}",
                    $"#{i + 1}: Chuyền {o[0]}, Triển khai {o[1]}, Cơ hội {o[2]}, Đội hình {o[3]}, Tuyến {o[4]}, Pressing {o[5]}")));
                return true;
            }
            catch (Exception ex) { if (request == tacticsVersion) live.Text = UserMessage.For(ex); return false; }
            finally { if (request == tacticsVersion) read.IsEnabled = true; }
        }
        read.Click += async (_, _) => await ReadTacticsAsync();
        // Grouped top-down: who (club) → which tactic → who to search for; data caveats sit last.
        Control Field(string label, Control input) { var f = ScoutField(label, input); f.Margin = new Thickness(0); return f; }
        Control Section(string title, bool first = false) => new Border
        {
            BorderBrush = UiKit.Brush("#2A3A4A"), BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0), Padding = new Thickness(0, first ? 0 : UiTokens.SpaceMd, 0, 0), Margin = new Thickness(0, first ? 0 : UiTokens.SpaceSm, 0, 0),
            Child = new TextBlock { Text = title, FontSize = UiTokens.FontCaption, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.TextSecondary, LetterSpacing = 0.6 },
        };
        foreach (var b in new[] { mine, clearClub, loadTactic, read }) b.HorizontalAlignment = HorizontalAlignment.Stretch;
        mine.HorizontalContentAlignment = clearClub.HorizontalContentAlignment = loadTactic.HorizontalContentAlignment = read.HorizontalContentAlignment = HorizontalAlignment.Center;
        settings.Children.Add(Section(Loc.T("1. TACTIC", "1. CHIẾN THUẬT"), first: true));
        settings.Children.Add(loadTactic); settings.Children.Add(loadStatus);
        settings.Children.Add(Field(Loc.T("Tactic source", "Nguồn chiến thuật"), source));
        settings.Children.Add(Field(Loc.T("Formation", "Sơ đồ"), formation));
        settings.Children.Add(Field(Loc.T("Style", "Lối đá"), style));
        settings.Children.Add(Section(Loc.T("2. TEAM (OPTIONAL)", "2. ĐỘI BÓNG (KHÔNG BẮT BUỘC)")));
        settings.Children.Add(mine);
        settings.Children.Add(Field(Loc.T("…or another club", "…hoặc CLB khác"), clubSearch));
        settings.Children.Add(clearClub);
        settings.Children.Add(read); settings.Children.Add(live);
        settings.Children.Add(Section(Loc.T("3. FIND PLAYERS", "3. TÌM CẦU THỦ")));
        settings.Children.Add(Field(Loc.T("Candidate pool", "Nguồn ứng viên"), scope));
        settings.Children.Add(Field(Loc.T("Selected position's role", "Vai trò của vị trí đang chọn"), roles));
        provenance.FontSize = UiTokens.FontCaption; provenance.Foreground = UiKit.TextMuted;
        settings.Children.Add(new Expander { Header = Loc.T("About this data", "Giới hạn dữ liệu"), Content = provenance, Background = Avalonia.Media.Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, UiTokens.SpaceSm, 0, 0) });
        read.IsVisible = false;
        var scoutPage = new StackPanel { Spacing = UiTokens.SpaceMd };
        var youthPage = new StackPanel { Spacing = UiTokens.SpaceMd };
        var pages = new TabControl { SelectedIndex = 0 };
        var library = new StackPanel { Spacing = UiTokens.SpaceMd, Children =
        {
            CommunityReferencePanel(name => { formation.SelectedItem = name; pages.SelectedIndex = 0; }),
            FmBaseLibraryPanel(name => { formation.SelectedItem = name; pages.SelectedIndex = 0; }),
        } };
        pages.ItemsSource = new[]
        {
            new TabItem { Header = Loc.T("Scout a position", "Tìm người theo vị trí"), Content = scoutPage },
            new TabItem { Header = Loc.T("Youth team", "Đội trẻ"), Content = youthPage },
            new TabItem { Header = Loc.T("Tactic library", "Thư viện chiến thuật"), Content = library },
        };
        source.SelectionChanged += (_, _) =>
        {
            if (source.SelectedIndex == 2) pages.SelectedIndex = 2;
            else if (pages.SelectedIndex == 2) pages.SelectedIndex = 0;
            liveAllowed = source.SelectedIndex != 2; live.IsVisible = liveAllowed && !string.IsNullOrWhiteSpace(live.Text);
            read.IsVisible = source.SelectedIndex == 1; // only meaningful when the tactic comes from the save
            if (source.SelectedIndex == 1) live.Text = Loc.T("Pick My team, then Read tactic instructions from the game. Formation/roles aren't detected automatically yet.", "Chọn Đội của tôi rồi bấm Đọc chỉ đạo chiến thuật từ game. Sơ đồ/vai trò chưa tự nhận ra được.");
        };
        Func<ScoutClub?, Task>? selectClubAsync = null;
        mine.Click += async (_, _) =>
        {
            mine.IsEnabled = false;
            try
            {
                if (backend.Data is not { } data) { live.Text = Loc.T("Load game data first.", "Tải dữ liệu Game trước đã."); return; }
                var managers = await Task.Run(() => ReadCurrentHumanManagers(data.Session).Where(m => m.Club is not null).ToArray());
                if (!ReferenceEquals(backend.Data, data)) return;
                managedTeams.Clear();
                foreach (var manager in managers) managedTeams[manager.Club!.Address] = manager.TeamAddress;
                var addresses = managedTeams.Keys;
                var owned = clubs.Where(c => addresses.Contains(c.Representative.Club!.Address)).ToArray();
                if (owned.Length == 1)
                {
                    if (selectClubAsync is not null) await selectClubAsync(owned[0]);
                    source.SelectedIndex = 1;
                    if (await ReadTacticsAsync())
                        live.Text += Loc.T("\n\nYour team is selected and its tactic instructions are read. The formation and roles used in FM can't be read from the save yet: pick the same formation as in game in the Formation box.", "\n\nĐã chọn đội của bạn và đọc chỉ đạo chiến thuật. Sơ đồ và vai trò đang dùng trong FM chưa đọc được từ save: hãy chọn sơ đồ giống trong game ở ô Sơ đồ.");
                    else if (anchor?.Club?.Address == owned[0].Representative.Club?.Address)
                        live.Text += Loc.T("\n\nYour team is selected. The formation and roles used in FM can't be read from the save yet: pick the same formation as in game in the Formation box.", "\n\nĐã chọn đội của bạn. Sơ đồ và vai trò đang dùng trong FM chưa đọc được từ save: hãy chọn sơ đồ giống trong game ở ô Sơ đồ.");
                }
                else live.Text = owned.Length == 0 ? Loc.T("No team managed by a human player was found.", "Chưa tìm thấy đội nào do người chơi dẫn dắt.") : Loc.T("Several human managers: pick the club from the list. ", "Có nhiều HLV người chơi: chọn CLB trong danh sách.") + string.Join(", ", owned.Select(c => c.Name));
            }
            catch (Exception ex) { live.Text = UserMessage.For(ex); }
            finally { mine.IsEnabled = true; }
        };
        Grid.SetColumn(pages, 1); workspace.Children.Add(pages);
        void ArrangeWorkspace()
        {
            bool wide = workspace.Bounds.Width >= 960;
            workspace.ColumnDefinitions = new ColumnDefinitions(wide ? $"{Math.Clamp(workspace.Bounds.Width * .21, 230, 300):0},*" : "*");
            workspace.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
            Grid.SetColumn(pages, wide ? 1 : 0); Grid.SetRow(pages, wide ? 0 : 1);
        }
        workspace.SizeChanged += (_, _) => ArrangeWorkspace();
        var split = new Grid { Name = "ScoutPitchAndCandidates", ColumnDefinitions = new ColumnDefinitions("300,*"), ColumnSpacing = UiTokens.SpaceMd, RowSpacing = UiTokens.SpaceMd };
        var pitchHost = new ContentControl();
        var pitchColumn = new StackPanel { Spacing = UiTokens.SpaceMd };
        pitchColumn.Children.Add(ConceptUi.Card(Loc.T("Formation", "Sơ đồ đội hình"), pitchHost));
        split.Children.Add(pitchColumn);
        var right = new StackPanel { Spacing = UiTokens.SpaceMd }; Grid.SetColumn(right, 1); split.Children.Add(right);
        var summary = ScoutText(Loc.T("Pick a position on the pitch.", "Chọn một vị trí trên sân."));
        var demands = new ContentControl { Content = ScoutText(Loc.T("Pick a position to see its key attributes.", "Chọn vị trí để xem các chỉ số quan trọng.")) };
        right.Children.Add(ScreenLayout.Cards(new[] { ConceptUi.Card(Loc.T("Role & duties", "Vai trò & nhiệm vụ"), ScreenLayout.Inset(summary)), ConceptUi.Card(Loc.T("Position needs", "Yêu cầu vị trí"), ScreenLayout.Inset(demands)) }, 240));
        var table = ToolGrid.Create(); table.Height = 350;
        ScoutColumn(table, Loc.T("Player", "Cầu thủ"), "Name", 130); ScoutColumn(table, Loc.T("Club", "CLB"), "Club", 105); ScoutColumn(table, Loc.T("Pos", "Vị trí"), "Pos", 70);
        ScoutColumn(table, Loc.T("Grade", "Hạng"), "Grade", 50); ScoutColumn(table, Loc.T("Score", "Điểm"), "Score", 70);
        ScoutColumn(table, "CA", "CA", 55); ScoutColumn(table, "PA", "PA", 55); ScoutColumn(table, Loc.T("Age", "Tuổi"), "Age", 45);
        table.Columns[0].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
        table.Columns[0].MinWidth = 110;
        var candidateHint = ScoutText(Loc.T("Click a position on the pitch\nto find candidates in the chosen data pool.", "Bấm một vị trí trên sân\nđể tìm ứng viên trong nguồn dữ liệu đã chọn."));
        candidateHint.TextAlignment = Avalonia.Media.TextAlignment.Center;
        candidateHint.HorizontalAlignment = HorizontalAlignment.Center; candidateHint.VerticalAlignment = VerticalAlignment.Center; candidateHint.Margin = new Thickness(UiTokens.SpaceXl); candidateHint.MaxWidth = 460; candidateHint.IsHitTestVisible = false;
        table.PropertyChanged += (_, change) => { if (change.Property == DataGrid.ItemsSourceProperty) candidateHint.IsVisible = table.ItemsSource is not System.Collections.IEnumerable items || !items.Cast<object>().Any(); };
        var nameFilter = new TextBox { Watermark = Loc.T("Player or club name…", "Tên cầu thủ hoặc CLB…"), MinWidth = 180, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontControl };
        NumericUpDown Limit(string hint) => new() { Minimum = 1, Maximum = 200, Value = null, Watermark = hint, Width = 72, Height = UiTokens.ControlCompact, MinHeight = UiTokens.ControlCompact, FontSize = UiTokens.FontControl, ShowButtonSpinner = false, FormatString = "0", HorizontalContentAlignment = HorizontalAlignment.Center };
        var maxAge = Limit(Loc.T("max", "tối đa")); maxAge.Maximum = 50; var minCa = Limit(Loc.T("min", "tối thiểu")); var minPa = Limit(Loc.T("min", "tối thiểu"));
        var filters = new WrapPanel { ItemSpacing = UiTokens.SpaceMd, LineSpacing = UiTokens.SpaceSm, Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm, UiTokens.SpaceMd, UiTokens.SpaceXs), Children = {
            ScoutField(Loc.T("Search", "Tìm"), nameFilter), ScoutField(Loc.T("Age ≤", "Tuổi ≤"), maxAge), ScoutField("CA ≥", minCa), ScoutField("PA ≥", minPa) } };
        right.Children.Add(ConceptUi.Card(Loc.T("Matching candidates · up to 100", "Ứng viên phù hợp · tối đa 100"), new StackPanel { Children = { filters, new Grid { Children = { table, candidateHint } } } }));
        var explanation = new ContentControl { Content = ScoutText(Loc.T("Pick a candidate to see strengths and things to watch.", "Chọn ứng viên để xem điểm mạnh và điểm cần lưu ý.")) }; right.Children.Add(ConceptUi.Card(Loc.T("Candidate analysis", "Phân tích ứng viên"), ScreenLayout.Inset(explanation)));
        var assign = new Button { Content = Loc.T("Put in position", "Xếp vào vị trí"), IsEnabled = false };
        var remove = new Button { Content = Loc.T("Remove from position", "Bỏ khỏi vị trí") };
        var open = new Button { Content = Loc.T("Open profile", "Mở hồ sơ"), IsEnabled = false };
        right.Children.Add(new WrapPanel { Children = { assign, remove, open, cancel } });
        scoutPage.Children.Add(split);
        var teamReport = ScoutText("");
        var autoFill = new Button { Content = Loc.T("Auto-pick strongest XI", "Tự xếp đội hình mạnh nhất") };
        var clearLineup = new Button { Content = Loc.T("Clear XI", "Xóa đội hình"), IsEnabled = false };
        var toRating = new Button { Content = Loc.T("Compare with a rival (Tactics Rating)", "So với đối thủ (Đánh giá chiến thuật)") };
        pitchColumn.Children.Insert(0, new WrapPanel { Children = { autoFill, clearLineup, toRating } });
        var lineScores = new ContentControl();
        var upgrades = new ContentControl();
        var suggest = new Button { Content = Loc.T("Suggest upgrades for weak spots", "Gợi ý người thay chỗ yếu"), IsEnabled = false };
        var radarBtn = new Button { Content = Loc.T("Moneyball Radar", "Radar chuyển nhượng"), Classes = { "accent" } };
        ToolTip.SetTip(radarBtn, Loc.T("Open Recruitment & Moneyball Radar for the active or weakest slot", "Mở Radar chuyển nhượng & Moneyball cho vị trí đang chọn hoặc yếu nhất"));
        pitchColumn.Children.Add(ConceptUi.Card(Loc.T("Simulated lineup rating", "Đánh giá đội hình mô phỏng"), ScreenLayout.Inset(new StackPanel { Spacing = UiTokens.SpaceMd, Children = { teamReport, lineScores, new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceXs, Children = { suggest, radarBtn } }, upgrades } })));
        void ArrangeScout()
        {
            bool wide = split.Bounds.Width >= 680;
            split.ColumnDefinitions = new ColumnDefinitions(wide ? $"{Math.Clamp(split.Bounds.Width * .40, 280, 520):0},*" : "*");
            split.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
            Grid.SetColumn(right, wide ? 1 : 0); Grid.SetRow(right, wide ? 0 : 1);
        }
        split.SizeChanged += (_, _) => ArrangeScout();
        scoutPage.Children.Add(new Expander { Header = Loc.T("How scores work", "Cách tính điểm"), Content = ScoutText(Loc.T("Score 0–100: 80% role attributes + 20% style demands, times position familiarity (55–100%), plus/minus preferred moves. S+ ≥95; S ≥90; A+ ≥85; A ≥75; B ≥65; C ≥55; D ≥45; E ≥35; F <35. This is the tool's own estimate.", "Điểm 0–100: 80% chỉ số vai trò + 20% yêu cầu lối đá, nhân với độ quen vị trí (55–100%), cộng/trừ theo thói quen. S+ ≥95; S ≥90; A+ ≥85; A ≥75; B ≥65; C ≥55; D ≥45; E ≥35; F <35. Đây là ước tính của tool.")) });
        bool SameTeam(PlayerRecord p) => anchor?.Club is { } selectedClub ? p.Club?.Address == selectedClub.Address
            : anchor?.PlayingTeamAddress is { } t && t != 0 && p.PlayingTeamAddress == t;
        var assignments = new Dictionary<string, (PlayerRecord Player, RoleDefinition Role)>();
        ScoutSlot? active = null; CancellationTokenSource? search = null; int version = 0;
        CancellationTokenSource? upgradeSearch = null; int upgradeVersion = 0;
        void CancelUpgrades(bool clearContent = true)
        {
            ++upgradeVersion;
            upgradeSearch?.Cancel();
            upgradeSearch?.Dispose();
            upgradeSearch = null;
            if (clearContent) upgrades.Content = null;
        }
        ScoutFormation Formation() => ScoutFormations.All.Single(f => f.Name == (string)formation.SelectedItem!);
        TacticalStyle Style() => (TacticalStyle)style.SelectedItem!;
        void Draw()
        {
            // Resize the field geometry, not its text/hit targets. A Viewbox made every label
            // unreadably small at the default desktop window width.
            double fieldWidth = pitchHost.Bounds.Width > 0 ? pitchHost.Bounds.Width : 410;
            double fieldHeight = Math.Clamp(fieldWidth * 1.08, 380, 520);
            var pitch = PitchSurface.Create(fieldWidth, fieldHeight);
            for (int stripe = 0; stripe < 10; stripe += 2)
            {
                var grass = new Avalonia.Controls.Shapes.Rectangle { Width = fieldWidth / 10, Height = fieldHeight, Fill = UiKit.Brush("#0A441B"), IsHitTestVisible = false };
                Canvas.SetLeft(grass, stripe * fieldWidth / 10); pitch.Children.Insert(0, grass);
            }
            foreach (var slot in Formation().Slots)
            {
                string shortPosition = slot.Position switch
                {
                    PlayerPosition.Goalkeeper => "GK", PlayerPosition.DefenderCentral => "CB", PlayerPosition.DefenderLeft => "LB", PlayerPosition.DefenderRight => "RB",
                    PlayerPosition.WingBackLeft => "LWB", PlayerPosition.WingBackRight => "RWB", PlayerPosition.DefensiveMidfielder => "DM",
                    PlayerPosition.MidfielderLeft => "LM", PlayerPosition.MidfielderRight => "RM", PlayerPosition.MidfielderCentral => "CM",
                    PlayerPosition.AttackingMidLeft => "LW", PlayerPosition.AttackingMidRight => "RW", PlayerPosition.AttackingMidCentral => "AM", _ => "ST",
                };
                // Token hierarchy: face, then the name (primary), then role and grade (secondary).
                var token = new StackPanel { Spacing = 1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                Border? scoreBadge = null; string? tip = null;
                TextBlock Line(string text, double size, bool strong, Avalonia.Media.IBrush brush) => new()
                {
                    Text = text, FontSize = size, FontWeight = strong ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal, Foreground = brush,
                    TextAlignment = Avalonia.Media.TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                };
                if (assignments.TryGetValue(slot.Id, out var picked))
                {
                    var rating = TacticalScout.Rate(picked.Player, picked.Role, slot.Position, Style());
                    string name = picked.Player.LastName ?? picked.Player.DisplayName;
                    var face = graphics.Image("person", picked.Player.Id, 34);
                    string initials = string.Concat((picked.Player.DisplayName ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
                    var avatar = new Grid { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
                    avatar.Children.Add(new Border { CornerRadius = new CornerRadius(17), Background = UiKit.Brush("#2B3A48"), BorderBrush = UiKit.Brush("#5B6B7A"), BorderThickness = new Thickness(1),
                        Child = new TextBlock { Text = initials, FontSize = UiTokens.FontCaption, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.TextSecondary, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                        IsVisible = !face.IsVisible });
                    avatar.Children.Add(new Border { CornerRadius = new CornerRadius(17), ClipToBounds = true, Child = face });
                    token.Children.Add(avatar);
                    token.Children.Add(Line(name, UiTokens.FontBody, true, UiKit.TextPrimary));
                    // Second line: role and duty in words ("W · Tấn công"); the fit score sits in a coloured badge on the corner.
                    string code = picked.Role.Code;
                    int paren = code.IndexOf(" (", StringComparison.Ordinal);
                    string roleShort = paren > 0 ? code[..paren] : code;
                    string duty = paren > 0 ? code[(paren + 2)..].TrimEnd(')') switch
                    {
                        "A" => Loc.T("Attack", "Tấn công"), "S" => Loc.T("Support", "Hỗ trợ"), "D" => Loc.T("Defend", "Phòng ngự"), var other => other,
                    } : "";
                    token.Children.Add(Line(duty.Length > 0 ? $"{roleShort} · {duty}" : roleShort, UiTokens.FontCaption, false, UiKit.TextSecondary));
                    string tone = rating.Score >= 80 ? "#22C55E" : rating.Score >= 70 ? "#84CC16" : rating.Score >= 60 ? "#EAB308" : "#F97316";
                    scoreBadge = new Border
                    {
                        CornerRadius = new CornerRadius(6), Background = UiKit.Brush(tone), Padding = new Thickness(UiTokens.SpaceXs, 2), Margin = new Thickness(0, 2, 2, 0),
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                        Child = new TextBlock { Text = $"{rating.Score:0}", FontSize = UiTokens.FontCaption, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = UiKit.Brush("#0B1220") },
                    };
                    tip = Loc.T($"{picked.Player.DisplayName}\n{WonderkidRoleGuide.Name(picked.Role)} ({code})\nRole fit: {rating.Score:0}/100 · grade {rating.Grade}",
                                $"{picked.Player.DisplayName}\n{WonderkidRoleGuide.Name(picked.Role)} ({code})\nĐộ hợp vai trò: {rating.Score:0}/100 · hạng {rating.Grade}");
                }
                else
                {
                    token.Children.Add(Line(shortPosition, UiTokens.FontControl, true, UiKit.TextPrimary));
                    token.Children.Add(Line(slot.RoleCode, UiTokens.FontCaption, false, UiKit.TextMuted));
                }
                double nearest = Formation().Slots.Where(s => s.Id != slot.Id && Math.Abs(s.Y - slot.Y) < .08)
                    .Select(s => Math.Abs(s.X - slot.X)).DefaultIfEmpty(1).Min();
                double slotWidth = Math.Min(96, nearest * fieldWidth - 8);
                bool filled = assignments.ContainsKey(slot.Id);
                double slotHeight = filled ? 76 : 50;
                var tokenHost = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
                tokenHost.Children.Add(token);
                if (scoreBadge is not null) tokenHost.Children.Add(scoreBadge);
                var button = new Button { Content = tokenHost, Width = slotWidth, Height = slotHeight, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0), Padding = new Thickness(2), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(active?.Id == slot.Id ? 2 : 1), BorderBrush = UiKit.Brush(active?.Id == slot.Id ? "#BB7EFF" : "#4A5865"), Background = active?.Id == slot.Id ? ConceptUi.Active : ConceptUi.Surface("#26313C", "#14212A") };
                ToolTip.SetTip(button, tip ?? slot.Position.ToString());
                Canvas.SetLeft(button, Math.Clamp(slot.X * fieldWidth - slotWidth / 2, 2, fieldWidth - slotWidth - 2));
                Canvas.SetTop(button, Math.Clamp(slot.Y * fieldHeight - slotHeight / 2, 2, fieldHeight - slotHeight - 2));
                button.Click += (_, _) =>
                {
                    active = slot;
                    roles.ItemsSource = TacticalScout.RolesFor(slot.Position).Select(r => r.Code).ToArray();
                    roles.SelectedItem = assignments.TryGetValue(slot.Id, out var existing) ? existing.Role.Code : slot.RoleCode;
                    Draw();
                };
                pitch.Children.Add(button);
            }
            pitchHost.Content = pitch;
            remove.IsEnabled = active is not null && assignments.ContainsKey(active.Id);
            clearLineup.IsEnabled = assignments.Count > 0;
            var ratings = Formation().Slots.Where(s => assignments.ContainsKey(s.Id)).Select(s => TacticalScout.Rate(assignments[s.Id].Player, assignments[s.Id].Role, s.Position, Style()).Score).ToArray();
            var placed = Formation().Slots.Where(s => assignments.ContainsKey(s.Id)).Select(s => (Slot: s, Score: TacticalScout.Rate(assignments[s.Id].Player, assignments[s.Id].Role, s.Position, Style()).Score)).ToArray();
            var lines = new StackPanel { Spacing = UiTokens.SpaceXs };
            foreach (var (code, title) in new[] { ("D", Loc.T("Defence", "Phòng ngự")), ("M", Loc.T("Midfield", "Tuyến giữa")), ("A", Loc.T("Attack", "Tấn công")) })
            {
                var inLine = placed.Where(x => Line(x.Slot.Position) == code).ToArray();
                if (inLine.Length == 0) continue;
                double avg = inLine.Average(x => x.Score);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*,44"), ColumnSpacing = UiTokens.SpaceSm };
                row.Children.Add(new TextBlock { Text = title, FontSize = UiTokens.FontBody, Foreground = UiKit.TextSecondary, VerticalAlignment = VerticalAlignment.Center });
                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = avg, Height = 8, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = UiKit.Brush(avg >= 75 ? "#4ADE80" : avg >= 55 ? "#FACC15" : "#F87171") };
                Grid.SetColumn(bar, 1); row.Children.Add(bar);
                var value = new TextBlock { Text = $"{avg:0}", FontSize = UiTokens.FontBody, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.TextPrimary, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(value, 2); row.Children.Add(value);
                lines.Children.Add(row);
            }
            if (placed.Length > 0)
            {
                var weakest = placed.OrderBy(x => x.Score).First();
                lines.Children.Add(ScoutText(Loc.T($"Weakest spot: {weakest.Slot.RoleCode} · {assignments[weakest.Slot.Id].Player.DisplayName} ({weakest.Score:0})", $"Chỗ yếu nhất: {weakest.Slot.RoleCode} · {assignments[weakest.Slot.Id].Player.DisplayName} ({weakest.Score:0})")));
            }
            lineScores.Content = lines;
            suggest.IsEnabled = placed.Length > 0;
            teamReport.Text = ratings.Length == 0 ? Loc.T("Simulated lineup: 0/11. Press Auto-pick strongest XI or fill each position.", "Đội hình mô phỏng: 0/11. Bấm Tự xếp đội hình mạnh nhất hoặc chọn từng vị trí.") : Loc.T($"Placed {ratings.Length}/11 | Average score of placed positions: {ratings.Average():0.0} ({TacticalScout.Grade(ratings.Average())})", $"Đã xếp {ratings.Length}/11 | Điểm trung bình các vị trí đã xếp: {ratings.Average():0.0} ({TacticalScout.Grade(ratings.Average())})");
            if (ratings.Length == 11 && assignments.Values.Count(a => a.Role.Primary.Contains(PlayerAttribute.Vision)) == 0) teamReport.Text += Loc.T(" | No creative player.", " | Thiếu người sáng tạo.");
            if (ratings.Length == 11 && assignments.Values.Count(a => a.Role.Code.EndsWith("(D)", StringComparison.Ordinal)) < 3) teamReport.Text += Loc.T(" | Few defensive duties; check cover.", " | Ít nhiệm vụ phòng ngự; xem lại bọc lót.");
        }
        CancellationTokenSource? debounceCts = null;
        bool isDetached = false;
        async Task Rank()
        {
            debounceCts?.Cancel(); debounceCts?.Dispose(); debounceCts = null;
            search?.Cancel(); search?.Dispose(); search = new(); var token = search.Token; int current = ++version;
            table.SelectedItem = null; table.ItemsSource = null; explanation.Content = ScoutText(Loc.T("Pick a candidate to see strengths and things to watch.", "Chọn ứng viên để xem điểm mạnh và điểm cần lưu ý."));
            assign.IsEnabled = open.IsEnabled = cancel.IsEnabled = false; summary.Text = Loc.T("Pick a position on the pitch.", "Chọn một vị trí trên sân.");
            if (active is null || roles.SelectedItem is not string code) { demands.Content = ScoutText(Loc.T("Pick a position to see its key attributes.", "Chọn vị trí để xem các chỉ số quan trọng.")); return; }
            var slot = active; var role = RoleScores.All.Single(r => r.Code == code); var chosenStyle = Style(); int source = scope.SelectedIndex;
            demands.Content = RoleRequirements(role, chosenStyle, null);
            table.ItemsSource = null; assign.IsEnabled = open.IsEnabled = false; cancel.IsEnabled = true; summary.Text = Loc.T("Rating…", "Đang chấm điểm…");
            try
            {
                string query = nameFilter.Text?.Trim() ?? ""; int? ageCap = (int?)maxAge.Value, caFloor = (int?)minCa.Value, paFloor = (int?)minPa.Value;
                var candidates = all.Where(p => (source == 2 || SameTeam(p)) && (source != 1 || p.Age is >= 0 and <= 21)
                    && (ageCap is null || p.Age is { } age && age <= ageCap) && (caFloor is null || p.CurrentAbility >= caFloor) && (paFloor is null || p.PotentialAbility >= paFloor)
                    && (query.Length == 0 || Fold(p.DisplayName).Contains(Fold(query)) || Fold(p.ClubName).Contains(Fold(query)))).ToArray();
                var ranked = await Task.Run(() => candidates
                    .Select(p => { token.ThrowIfCancellationRequested(); var r = TacticalScout.Rate(p, role, slot.Position, chosenStyle); return new ScoutCandidate(p, r, p.DisplayName, p.ClubName, p.PositionSummary, r.Grade, r.Score.ToString("0.0"), p.CurrentAbility.ToString(), p.PotentialAbility > 0 ? p.PotentialAbility.ToString() : "?", p.Age?.ToString() ?? "?"); })
                    .OrderByDescending(p => p.Rating.Score).Take(100).ToArray(), token);
                if (current != version || token.IsCancellationRequested) return;
                table.ItemsSource = ranked; summary.Text = Loc.T($"{WonderkidRoleGuide.Name(role)} · {code}\n{WonderkidRoleGuide.Duty(role)} · {WonderkidRoleGuide.PositionName(slot.Position)}\nTop {ranked.Length} candidates · {Formation().Name}", $"{WonderkidRoleGuide.Name(role)} · {code}\n{WonderkidRoleGuide.Duty(role)} · {WonderkidRoleGuide.PositionName(slot.Position)}\n{ranked.Length} ứng viên đầu · {Formation().Name}");
            }
            catch (OperationCanceledException) { if (current == version) summary.Text = Loc.T("Search stopped.", "Đã dừng tìm."); }
            catch (Exception ex) { if (current == version) summary.Text = UserMessage.For(ex); }
            finally { if (current == version) cancel.IsEnabled = false; }
        }
        async void ScheduleRank()
        {
            debounceCts?.Cancel(); debounceCts?.Dispose();
            var cts = debounceCts = new CancellationTokenSource();
            try
            {
                await Task.Delay(150, cts.Token).ConfigureAwait(false);
                if (isDetached || cts.IsCancellationRequested) return;
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    if (!isDetached && !cts.IsCancellationRequested) await Rank();
                });
            }
            catch (OperationCanceledException) { }
        }
        roles.SelectionChanged += async (_, _) => await Rank();
        nameFilter.TextChanged += (_, _) => ScheduleRank();
        foreach (var limit in new[] { maxAge, minCa, minPa }) limit.ValueChanged += (_, _) => ScheduleRank();
        scope.SelectionChanged += async (_, _) => await Rank();
        style.SelectionChanged += async (_, _) => { Draw(); await Rank(); };
        formation.SelectionChanged += async (_, _) => { assignments.Clear(); active = null; roles.SelectedItem = null; CancelUpgrades(); await Rank(); Draw(); };
        table.SelectionChanged += (_, _) =>
        {
            assign.IsEnabled = open.IsEnabled = table.SelectedItem is ScoutCandidate;
            if (table.SelectedItem is ScoutCandidate c && roles.SelectedItem is string selectedCode)
            {
                var role = RoleScores.All.Single(r => r.Code == selectedCode);
                explanation.Content = CandidateAnalysis(c.Player, c.Rating, role);
                demands.Content = RoleRequirements(role, Style(), c.Player);
            }
            else explanation.Content = ScoutText(Loc.T("Pick a candidate to see strengths and things to watch.", "Chọn ứng viên để xem điểm mạnh và điểm cần lưu ý."));
        };
        void AssignSelected()
        {
            if (active is null || table.SelectedItem is not ScoutCandidate c || roles.SelectedItem is not string code) return;
            foreach (var key in assignments.Where(a => a.Value.Player.Address == c.Player.Address).Select(a => a.Key).ToArray()) assignments.Remove(key);
            assignments[active.Id] = (c.Player, RoleScores.All.Single(r => r.Code == code)); Draw();
        }
        assign.Click += (_, _) => AssignSelected();
        table.DoubleTapped += (_, e) =>
        {
            if (!UiKit.OnRow(e) || table.SelectedItem is not ScoutCandidate c) return;
            if (active is not null && roles.SelectedItem is string) AssignSelected();
            else OpenPlayerFromSquad(c.Player);
        };
        remove.Click += (_, _) => { if (active is not null) assignments.Remove(active.Id); Draw(); };
        open.Click += (_, _) => { if (table.SelectedItem is ScoutCandidate c) OpenPlayerFromSquad(c.Player); };
        cancel.Click += (_, _) => search?.Cancel();
        root.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            debounceCts?.Cancel(); debounceCts?.Dispose(); debounceCts = null;
            search?.Cancel(); search?.Dispose(); search = null;
            CancelUpgrades(clearContent: false);
            ++version; ++tacticsVersion; read.IsEnabled = true;
        };
        autoFill.Click += (_, _) =>
        {
            if (anchor is null) { teamReport.Text = Loc.T("Pick a club (or My team) before auto-picking.", "Chọn CLB (hoặc Đội của tôi) trước khi tự xếp."); return; }
            var squad = all.Where(SameTeam).ToArray();
            if (squad.Length == 0) { teamReport.Text = Loc.T("This club has no players in the loaded data.", "CLB này chưa có cầu thủ nào trong dữ liệu đã tải."); return; }
            var best = RateTactics(squad, Formation(), Style());
            assignments.Clear(); CancelUpgrades();
            foreach (var pick in best.Picks) if (pick.Player is { } player) assignments[pick.Slot.Id] = (player, pick.Role);
            Draw();
        };
        clearLineup.Click += (_, _) => { assignments.Clear(); CancelUpgrades(); Draw(); };
        toRating.Click += (_, _) => ShowModule("Tactics Rating");
        radarBtn.Click += (_, _) =>
        {
            var formationNow = Formation();
            var styleNow = Style();
            PlayerPosition pos;
            RoleDefinition targetRole;
            PlayerRecord? starter = null;

            if (active is not null)
            {
                pos = active.Position;
                if (assignments.TryGetValue(active.Id, out var assigned))
                {
                    starter = assigned.Player;
                    targetRole = assigned.Role;
                }
                else
                {
                    targetRole = roles.SelectedItem is string code
                        ? RoleScores.All.FirstOrDefault(r => r.Code == code) ?? ScoutFormations.Role(active)
                        : ScoutFormations.Role(active);
                }
            }
            else if (assignments.Count > 0)
            {
                var weakest = formationNow.Slots
                    .Where(s => assignments.ContainsKey(s.Id))
                    .Select(s => (Slot: s, Pick: assignments[s.Id], Score: TacticalScout.Rate(assignments[s.Id].Player, assignments[s.Id].Role, s.Position, styleNow).Score))
                    .OrderBy(x => x.Score)
                    .First();
                pos = weakest.Slot.Position;
                targetRole = weakest.Pick.Role;
                starter = weakest.Pick.Player;
            }
            else
            {
                var fallback = formationNow.Slots.First();
                pos = fallback.Position;
                targetRole = ScoutFormations.Role(fallback);
            }

            OpenRecruitmentRadarWindow(anchor?.Club, starter, pos, targetRole, styleNow);
        };
        suggest.Click += async (_, _) =>
        {
            CancelUpgrades(clearContent: false);
            upgradeSearch = new();
            var token = upgradeSearch.Token;
            int upgradeRequest = upgradeVersion;
            var formationNow = Formation(); var styleNow = Style();
            var weak = formationNow.Slots.Where(x => assignments.ContainsKey(x.Id))
                .Select(x => (Slot: x, Current: assignments[x.Id], Score: TacticalScout.Rate(assignments[x.Id].Player, assignments[x.Id].Role, x.Position, styleNow).Score))
                .OrderBy(x => x.Score).Take(3).ToArray();
            var taken = assignments.Values.Select(a => a.Player.Address).ToHashSet();
            upgrades.Content = ScoutText(Loc.T("Searching all loaded data…", "Đang tìm trong toàn bộ dữ liệu đã tải…")); suggest.IsEnabled = false;
            try
            {
                var found = await Task.Run(() => weak.Select(w => (w.Slot, w.Current, w.Score, Options: all
                    .Where(p => !taken.Contains(p.Address) && !SameTeam(p))
                    .Select(p => { token.ThrowIfCancellationRequested(); return (Player: p, Score: TacticalScout.Rate(p, w.Current.Role, w.Slot.Position, styleNow).Score); })
                    .Where(o => o.Score >= w.Score + 3).OrderByDescending(o => o.Score).Take(3).ToArray())).ToArray(), token);
                if (upgradeRequest != upgradeVersion || token.IsCancellationRequested || isDetached) return;
                var list = new StackPanel { Spacing = UiTokens.SpaceSm };
                foreach (var (slot, current, score, options) in found)
                {
                    list.Children.Add(new TextBlock { Text = Loc.T($"{slot.RoleCode} · now {current.Player.DisplayName} ({score:0})", $"{slot.RoleCode} · đang đá: {current.Player.DisplayName} ({score:0})"), FontSize = UiTokens.FontBody, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiKit.TextPrimary });
                    if (options.Length == 0) { list.Children.Add(ScoutText(Loc.T("Nobody clearly better in the data.", "Không có ai tốt hơn hẳn trong dữ liệu."))); continue; }
                    foreach (var (player, value) in options)
                    {
                        var open = new Button { Content = $"{player.DisplayName} · {player.ClubName} · {Loc.F(Loc.T("{0} yrs", "{0} tuổi"), player.Age?.ToString() ?? "?")} · {value:0} (+{value - score:0})",
                            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, FontSize = UiTokens.FontBody };
                        ToolTip.SetTip(open, Loc.T("Open player profile", "Mở hồ sơ cầu thủ"));
                        open.Click += (_, _) => OpenPlayerFromSquad(player);
                        list.Children.Add(open);
                    }
                }
                list.Children.Add(ScoutText(Loc.T("Searched outside your club, same role and style. Transfer fees and whether he'd sign aren't considered.", "Tìm ngoài CLB của bạn, cùng vai trò và lối đá. Chưa tính phí chuyển nhượng hay khả năng ký được.")));
                upgrades.Content = list;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (upgradeRequest == upgradeVersion && !isDetached) upgrades.Content = ScoutText(UserMessage.For(ex)); }
            finally { if (upgradeRequest == upgradeVersion && !isDetached) suggest.IsEnabled = assignments.Count > 0; }
        };
        var resetYouth = AttachYouthScout(youthPage, all, () => anchor, SameTeam, Style);
        style.SelectionChanged += (_, _) => resetYouth();
        selectClubAsync = async picked =>
        {
            selectedClub = picked;
            anchor = picked?.Representative;
            if (clubSearch.Text != (picked?.Name ?? "")) clubSearch.Text = picked?.Name ?? "";
            clearClub.IsEnabled = anchor is not null;
            ++tacticsVersion; read.IsEnabled = true;
            assignments.Clear(); CancelUpgrades(); live.Text = ""; resetYouth(); Draw(); await Rank();
        };
        clubSearch.SelectionChanged += async (_, _) =>
        {
            if (clubSearch.SelectedItem is ScoutClub c && !ReferenceEquals(selectedClub, c)) await selectClubAsync(c);
        };
        clearClub.Click += async (_, _) =>
        {
            clubSearch.SelectedItem = null;
            clubSearch.Text = "";
            if (selectedClub is not null || anchor is not null) await selectClubAsync(null);
        };
        pitchHost.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > .5) Draw(); };
        if (pendingSquadPreset is { } preset)
        {
            pendingSquadPreset = null;
            selectedClub = clubs.FirstOrDefault(c => c.Representative.Club?.Address == preset.Club.Club?.Address);
            anchor = selectedClub?.Representative ?? preset.Club;
            clubSearch.SelectedItem = selectedClub;
            clubSearch.Text = selectedClub?.Name ?? preset.Club.ClubName;
            clearClub.IsEnabled = anchor is not null;
            formation.SelectedItem = preset.Formation; style.SelectedItem = preset.Style;
            assignments.Clear();
            foreach (var (slot, pick) in preset.Assignments) assignments[slot] = pick;
            resetYouth();
        }
        Draw(); return root;
    }
}
