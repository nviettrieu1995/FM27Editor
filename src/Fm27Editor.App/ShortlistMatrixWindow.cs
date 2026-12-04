using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed record MatrixRowFilterOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    sealed record MatrixBucketOption(string Key, string Label, string? BucketId)
    {
        public override string ToString() => Label;
    }

    sealed record MatrixDisplayRow(
        ShortlistMatrixRow Source,
        string GroupTag,
        string MetricLabel,
        string[] CellTexts,
        ShortlistHeatmapCell[] Cells);

    Window? shortlistMatrixWindow;

    /// <summary>Opens the Multi-Player Shortlist Comparison Matrix window for 2–8 players.</summary>
    internal void OpenShortlistMatrixWindow(IReadOnlyList<PlayerRecord> players) =>
        OpenShortlistMatrixWindow(players, position: null, role: null, style: TacticalStyle.Balanced, initialBucketId: null);

    /// <summary>Opens the Multi-Player Shortlist Comparison Matrix window seeded with optional tactical settings and shortlist bucket.</summary>
    internal void OpenShortlistMatrixWindow(
        IReadOnlyList<PlayerRecord> players,
        PlayerPosition? position,
        RoleDefinition? role,
        TacticalStyle style,
        string? initialBucketId = null)
    {
        ArgumentNullException.ThrowIfNull(players);

        shortlistMatrixWindow?.Close();

        var window = new Window
        {
            Title = Loc.T("Shortlist Comparison Matrix", "Ma trận so sánh cầu thủ"),
            Width = 1220,
            Height = 780,
            MinWidth = 880,
            MinHeight = 540,
            Background = UiKit.WindowBg,
            Foreground = UiKit.TextPrimary,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.Content = BuildShortlistMatrixPanel(players, position, role, style, title => window.Title = title, initialBucketId);
        shortlistMatrixWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(shortlistMatrixWindow, window))
                shortlistMatrixWindow = null;
        };
        window.Show(this);
    }

    /// <summary>Builds the Multi-Player Shortlist Comparison Matrix panel (embeddable or hosted in a window).</summary>
    internal Control BuildShortlistMatrixPanel(
        IReadOnlyList<PlayerRecord> players,
        PlayerPosition? initialPosition = null,
        RoleDefinition? initialRole = null,
        TacticalStyle initialStyle = TacticalStyle.Balanced,
        Action<string>? setTitle = null,
        string? initialBucketId = null)
    {
        ArgumentNullException.ThrowIfNull(players);

        IReadOnlyList<PlayerRecord> activePlayers = players;
        var initialMatrix = ShortlistMatrix.Build(activePlayers, initialPosition, initialRole, initialStyle);
        ShortlistMatrixResult currentMatrix = initialMatrix;

        var root = new DockPanel { Margin = new Thickness(UiTokens.SpaceLg) };
        root.Styles.Add(new Style(x => x.OfType<ComboBox>())
        {
            Setters =
            {
                new Setter(ComboBox.HeightProperty, UiTokens.ControlCompact),
                new Setter(ComboBox.MinHeightProperty, UiTokens.ControlCompact),
                new Setter(ComboBox.FontSizeProperty, UiTokens.FontControl),
                new Setter(ComboBox.CornerRadiusProperty, new CornerRadius(6)),
            },
        });
        root.Styles.Add(new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(Button.HeightProperty, UiTokens.ControlCompact),
                new Setter(Button.MinHeightProperty, UiTokens.ControlCompact),
                new Setter(Button.FontSizeProperty, UiTokens.FontControl),
                new Setter(Button.CornerRadiusProperty, new CornerRadius(6)),
            },
        });

        var bucketBox = new ComboBox
        {
            MinWidth = 195,
        };

        var positionBox = new ComboBox
        {
            ItemsSource = Enum.GetValues<PlayerPosition>(),
            SelectedItem = initialMatrix.Position,
            MinWidth = 175,
        };
        ScreenLayout.ScoutPicker(positionBox);

        var roleBox = new ComboBox { MinWidth = 230 };
        ScreenLayout.ScoutPicker(roleBox);

        bool suppressEvents = false;
        void PopulateRoles(RoleDefinition? preferred)
        {
            suppressEvents = true;
            try
            {
                var pos = (PlayerPosition)(positionBox.SelectedItem ?? initialMatrix.Position);
                var available = TacticalScout.RolesFor(pos);
                if (available.Count == 0) available = RoleScores.All;
                var codes = available.Select(r => r.Code).ToArray();
                roleBox.ItemsSource = codes;
                roleBox.SelectedItem = preferred is not null && codes.Contains(preferred.Code)
                    ? preferred.Code
                    : codes.FirstOrDefault();
            }
            finally
            {
                suppressEvents = false;
            }
        }
        PopulateRoles(initialMatrix.Role);

        var styleBox = new ComboBox
        {
            ItemsSource = Enum.GetValues<TacticalStyle>(),
            SelectedItem = initialStyle,
            MinWidth = 155,
        };
        ScreenLayout.ScoutPicker(styleBox);

        var filterOptions = new[]
        {
            new MatrixRowFilterOption("all", Loc.T("All metrics & attributes", "Tất cả chỉ số")),
            new MatrixRowFilterOption("summary", Loc.T("Summary & financials", "Tổng quan & tài chính")),
            new MatrixRowFilterOption("primary", Loc.T("Primary attributes (×3)", "Chỉ số chính (×3)")),
            new MatrixRowFilterOption("secondary", Loc.T("Secondary attributes (×2)", "Chỉ số phụ (×2)")),
        };
        var rowFilterBox = new ComboBox
        {
            ItemsSource = filterOptions,
            SelectedIndex = 0,
            MinWidth = 195,
        };

        var exportCsvBtn = new Button
        {
            Content = Loc.T("Export CSV", "Xuất CSV"),
            Padding = new Thickness(10, 0),
            IsEnabled = false,
        };
        var exportMdBtn = new Button
        {
            Content = Loc.T("Export Markdown", "Xuất Markdown"),
            Padding = new Thickness(10, 0),
            IsEnabled = false,
        };
        var copyMdBtn = new Button
        {
            Content = Loc.T("Copy Markdown", "Chép Markdown"),
            Padding = new Thickness(10, 0),
            Classes = { "accent" },
            IsEnabled = false,
        };
        var exportFeedback = new TextBlock
        {
            FontSize = UiTokens.FontCaption,
            Foreground = UiKit.Brush("#34D399"),
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };

        IReadOnlyList<PlayerRecord> ResolveKnownPlayers()
        {
            var pool = ScoutPlayers();
            return pool.Count > 0 ? pool : players;
        }

        IReadOnlyList<PlayerRecord> ResolveBucketPlayers(MatrixBucketOption option)
        {
            if (option.Key == "selection")
                return players;

            var known = ResolveKnownPlayers();
            if (option.Key == "all-starred")
            {
                var starredBucket = ShortlistStore.Shared.GetDefaultBucket();
                var starredBucketIds = starredBucket.Entries.Select(e => e.PlayerId).ToHashSet();
                return known
                    .Where(p => p.Id is { } id && (FavoriteStore.Contains(id) || starredBucketIds.Contains(id)))
                    .OrderByDescending(p => p.CurrentAbility)
                    .ToList();
            }

            if (option.BucketId is { } bucketId && ShortlistStore.Shared.GetBucket(bucketId) is { } bucket)
            {
                var byId = known
                    .Where(p => p.Id is not null)
                    .GroupBy(p => p.Id!.Value)
                    .ToDictionary(g => g.Key, g => g.First());
                var list = new List<PlayerRecord>();
                foreach (var entry in bucket.Entries)
                {
                    if (byId.TryGetValue(entry.PlayerId, out var p))
                        list.Add(p);
                }
                return list.OrderByDescending(p => p.CurrentAbility).ToList();
            }

            return players;
        }

        void PopulateBucketPicker(string? selectKey)
        {
            suppressEvents = true;
            try
            {
                var options = new List<MatrixBucketOption>();
                if (players.Count > 0)
                {
                    options.Add(new MatrixBucketOption(
                        "selection",
                        Loc.T($"Current Selection ({players.Count})", $"Đang chọn ({players.Count})"),
                        null));
                }
                options.Add(new MatrixBucketOption(
                    "all-starred",
                    Loc.T("All Starred", "Tất cả Yêu thích"),
                    null));

                foreach (var bucket in ShortlistStore.Shared.ListBuckets())
                {
                    options.Add(new MatrixBucketOption(
                        $"bucket:{bucket.Id}",
                        $"{bucket.Name} ({bucket.Entries.Count})",
                        bucket.Id));
                }

                bucketBox.ItemsSource = options;
                var picked = options.FirstOrDefault(o => string.Equals(o.Key, selectKey, StringComparison.Ordinal))
                    ?? (initialBucketId is not null
                        ? options.FirstOrDefault(o => string.Equals(o.BucketId, initialBucketId, StringComparison.Ordinal))
                        : null)
                    ?? options.FirstOrDefault();
                bucketBox.SelectedItem = picked;
                if (picked is not null)
                    activePlayers = ResolveBucketPlayers(picked);
            }
            finally
            {
                suppressEvents = false;
            }
        }
        PopulateBucketPicker(initialBucketId is not null ? $"bucket:{initialBucketId}" : (players.Count > 0 ? "selection" : "all-starred"));

        if (initialBucketId is not null)
        {
            initialMatrix = ShortlistMatrix.Build(activePlayers, initialPosition, initialRole, initialStyle);
            suppressEvents = true;
            try { positionBox.SelectedItem = initialMatrix.Position; }
            finally { suppressEvents = false; }
            PopulateRoles(initialMatrix.Role);
        }

        var metaPills = new WrapPanel { ItemSpacing = UiTokens.SpaceXs, LineSpacing = UiTokens.SpaceXs };
        var playerCardsStrip = new WrapPanel { ItemSpacing = UiTokens.SpaceSm, LineSpacing = UiTokens.SpaceSm };

        var headerStack = new StackPanel
        {
            Spacing = UiTokens.SpaceSm,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceMd),
            Children =
            {
                new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = Loc.T("Shortlist Comparison Matrix", "Ma trận so sánh cầu thủ"),
                            FontSize = UiTokens.FontTitle,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = UiKit.TextPrimary,
                        },
                        new TextBlock
                        {
                            Text = Loc.T(
                                "Compare 2–8 shortlisted targets side by side with role fit, heatmap leaders, wages, and key attributes.",
                                "So sánh 2–8 cầu thủ cạnh nhau theo độ hợp vai trò, chỉ số nổi bật (heatmap), lương và thuộc tính trọng tâm."),
                            FontSize = UiTokens.FontBody,
                            Foreground = UiKit.TextMuted,
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                },
                new WrapPanel
                {
                    ItemSpacing = UiTokens.SpaceSm,
                    LineSpacing = UiTokens.SpaceXs,
                    Children =
                    {
                        bucketBox, positionBox, roleBox, styleBox, rowFilterBox,
                        exportCsvBtn, exportMdBtn, copyMdBtn, exportFeedback,
                    },
                },
                metaPills,
                playerCardsStrip,
            },
        };
        DockPanel.SetDock(headerStack, Dock.Top);
        root.Children.Add(headerStack);

        var grid = ToolGrid.Create();
        grid.CanUserSortColumns = false;
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.RowHeight = 30;

        var tableHost = ScreenLayout.TableState(grid, out var emptyState);
        emptyState.IsVisible = false;
        root.Children.Add(UiKit.Card("Side-by-side matrix", tableHost, fill: true));

        void OpenPlayerInMain(PlayerRecord player)
        {
            PickPlayer(player);
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        void RenderMatrix()
        {
            var pos = (PlayerPosition)(positionBox.SelectedItem ?? initialMatrix.Position);
            var roleCode = roleBox.SelectedItem as string;
            var role = RoleScores.All.FirstOrDefault(r => r.Code == roleCode) ?? initialMatrix.Role;
            var style = (TacticalStyle)(styleBox.SelectedItem ?? initialStyle);
            string rowFilter = (rowFilterBox.SelectedItem as MatrixRowFilterOption)?.Key ?? "all";

            var matrix = ShortlistMatrix.Build(activePlayers, pos, role, style);
            currentMatrix = matrix;

            bool hasPlayers = matrix.Players.Count > 0;
            exportCsvBtn.IsEnabled = hasPlayers;
            exportMdBtn.IsEnabled = hasPlayers;
            copyMdBtn.IsEnabled = hasPlayers;

            string baseTitle = Loc.T("Shortlist Comparison Matrix", "Ma trận so sánh cầu thủ");
            string activeListName = (bucketBox.SelectedItem as MatrixBucketOption)?.Label ?? "";
            setTitle?.Invoke(matrix.Players.Count > 0
                ? $"{baseTitle} · {matrix.Role.Code} ({matrix.Players.Count})"
                : string.IsNullOrEmpty(activeListName) ? baseTitle : $"{baseTitle} · {activeListName}");

            metaPills.Children.Clear();
            metaPills.Children.Add(UiKit.MetaPill(
                Loc.T($"Comparing {matrix.Players.Count} players", $"Đang so sánh {matrix.Players.Count} cầu thủ"),
                highlight: matrix.Players.Count >= ShortlistMatrix.MinPlayers));
            metaPills.Children.Add(UiKit.MetaPill($"{WonderkidRoleGuide.PositionName(matrix.Position)} · {matrix.Role.Code}"));
            if (matrix.WasTruncated)
            {
                metaPills.Children.Add(UiKit.MetaPill(
                    Loc.T($"Capped at {ShortlistMatrix.MaxPlayers} of {matrix.InputCount}", $"Giới hạn {ShortlistMatrix.MaxPlayers}/{matrix.InputCount} cầu thủ"),
                    highlight: true));
            }
            if (matrix.Players.Count is > 0 and < ShortlistMatrix.MinPlayers)
            {
                metaPills.Children.Add(UiKit.MetaPill(
                    Loc.T("Select at least 2 players for side-by-side leaders", "Chọn ít nhất 2 cầu thủ để đối chiếu"),
                    highlight: true));
            }

            playerCardsStrip.Children.Clear();
            foreach (var col in matrix.Players)
            {
                var openBtn = new Button
                {
                    Content = Loc.T("Open", "Mở"),
                    Padding = new Thickness(8, 0),
                    Height = 22,
                    MinHeight = 22,
                    FontSize = UiTokens.FontCaption,
                };
                var capturedPlayer = col.Player;
                openBtn.Click += (_, _) => OpenPlayerInMain(capturedPlayer);

                var topLine = new DockPanel { LastChildFill = true };
                DockPanel.SetDock(openBtn, Dock.Right);
                topLine.Children.Add(openBtn);
                topLine.Children.Add(new TextBlock
                {
                    Text = col.DisplayName,
                    FontSize = UiTokens.FontBody,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = col.IsBestOverallFit ? UiKit.Brush("#6EE7B7") : UiKit.TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                });

                var subInfo = string.IsNullOrWhiteSpace(col.ClubName)
                    ? $"{col.PositionSummary} · CA {col.CurrentAbility}/{col.PotentialAbility}"
                    : $"{col.ClubName} · {col.PositionSummary} · CA {col.CurrentAbility}";

                var scoreText = Loc.T(
                    $"Fit {col.RoleFitScore.ToString("0.0", CultureInfo.InvariantCulture)} ({col.RoleFitGrade})",
                    $"Hợp {col.RoleFitScore.ToString("0.0", CultureInfo.InvariantCulture)} ({col.RoleFitGrade})");
                if (col.IsBestOverallFit)
                    scoreText += Loc.T(" · ★ Top", " · ★ Tốt nhất");

                var cardBody = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        topLine,
                        new TextBlock
                        {
                            Text = subInfo,
                            FontSize = UiTokens.FontCaption,
                            Foreground = UiKit.TextMuted,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                        },
                        new TextBlock
                        {
                            Text = scoreText,
                            FontSize = UiTokens.FontCaption,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = col.IsBestOverallFit ? UiKit.Brush("#34D399") : UiKit.Brush("#C084FC"),
                        },
                    },
                };

                var card = new Border
                {
                    Width = 225,
                    Background = col.IsBestOverallFit ? UiKit.Brush("#0D2620") : UiKit.Surface,
                    BorderBrush = col.IsBestOverallFit ? UiKit.Brush("#10B981") : UiKit.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 6),
                    Child = cardBody,
                };
                playerCardsStrip.Children.Add(card);
            }

            if (matrix.Players.Count == 0)
            {
                grid.Columns.Clear();
                ToolGrid.SetItems(grid, Array.Empty<MatrixDisplayRow>());
                emptyState.IsVisible = true;
                emptyState.Content = ScreenLayout.Empty(
                    Loc.T("No players to compare", "Chưa có cầu thủ để so sánh"),
                    Loc.T(
                        "Select 2–8 players in the Players table (Ctrl/Shift+Click) or pick a non-empty shortlist bucket.",
                        "Chọn 2–8 cầu thủ trong bảng Cầu thủ (Ctrl/Shift+Click) hoặc chọn một danh sách có cầu thủ."));
                return;
            }

            emptyState.IsVisible = false;
            grid.Columns.Clear();

            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = ToolGrid.Header(Loc.T("Metric", "Chỉ số"), Loc.T("Comparison metric or role attribute", "Tiêu chí so sánh hoặc thuộc tính vai trò"), HorizontalAlignment.Left),
                Width = new DataGridLength(195),
                MinWidth = 155,
                CellTemplate = new FuncDataTemplate<MatrixDisplayRow>((row, _) =>
                {
                    var panel = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 0) };
                    if (!string.IsNullOrEmpty(row.GroupTag))
                    {
                        var tagBg = row.Source.Kind switch
                        {
                            ShortlistMatrixRowKind.PrimaryAttribute => "#321653",
                            ShortlistMatrixRowKind.SecondaryAttribute => "#1E293B",
                            _ => "#191D2B",
                        };
                        var tagFg = row.Source.Kind switch
                        {
                            ShortlistMatrixRowKind.PrimaryAttribute => "#E9D5FF",
                            ShortlistMatrixRowKind.SecondaryAttribute => "#93C5FD",
                            _ => "#94A3B8",
                        };
                        var pill = new Border
                        {
                            Background = UiKit.Brush(tagBg),
                            CornerRadius = new CornerRadius(3),
                            Padding = new Thickness(5, 1),
                            Margin = new Thickness(6, 0, 0, 0),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = row.GroupTag,
                                FontSize = 10,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = UiKit.Brush(tagFg),
                            },
                        };
                        DockPanel.SetDock(pill, Dock.Right);
                        panel.Children.Add(pill);
                    }
                    var label = new TextBlock
                    {
                        Text = row.MetricLabel,
                        FontWeight = row.Source.Kind == ShortlistMatrixRowKind.PrimaryAttribute
                            ? FontWeight.SemiBold
                            : FontWeight.Normal,
                        Foreground = UiKit.TextPrimary,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    ToolTip.SetTip(label, row.MetricLabel);
                    panel.Children.Add(label);
                    return panel;
                }),
            });

            for (int i = 0; i < matrix.Players.Count; i++)
            {
                int colIndex = i;
                var playerCol = matrix.Players[i];
                string headerText = $"{playerCol.DisplayName} ({playerCol.RoleFitScore.ToString("0.0", CultureInfo.InvariantCulture)})";
                string tip = string.IsNullOrWhiteSpace(playerCol.ClubName)
                    ? $"{playerCol.DisplayName} · {playerCol.PositionSummary} · {playerCol.RoleFitGrade}"
                    : $"{playerCol.DisplayName} ({playerCol.ClubName}) · {playerCol.PositionSummary} · {playerCol.RoleFitGrade}";

                grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = ToolGrid.Header(headerText, tip, HorizontalAlignment.Center),
                    Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                    MinWidth = 108,
                    CellTemplate = new FuncDataTemplate<MatrixDisplayRow>((row, _) =>
                    {
                        var cell = row.Cells[colIndex];
                        string text = row.CellTexts[colIndex];

                        string bgHex = "transparent";
                        string borderHex = "transparent";
                        string fgHex = "#E2E8F0";
                        FontWeight weight = FontWeight.Normal;

                        if (cell.IsBest)
                        {
                            bgHex = "#064E3B";
                            borderHex = "#10B981";
                            fgHex = "#6EE7B7";
                            weight = FontWeight.Bold;
                        }
                        else if (cell.IsWorst)
                        {
                            bgHex = "#3A1822";
                            borderHex = "#7F1D1D";
                            fgHex = "#FCA5A5";
                        }
                        else if (cell.NumericValue.HasValue && row.Source.MinValue is { } minV && row.Source.MaxValue is { } maxV && maxV - minV > 1e-9)
                        {
                            if (cell.NormalizedHeat >= 0.70)
                            {
                                bgHex = "#102B24";
                                fgHex = "#A7F3D0";
                                weight = FontWeight.SemiBold;
                            }
                            else if (cell.NormalizedHeat <= 0.30)
                            {
                                bgHex = "#2A1824";
                                fgHex = "#FDBA74";
                            }
                        }

                        var pill = new Border
                        {
                            Background = bgHex == "transparent" ? Brushes.Transparent : UiKit.Brush(bgHex),
                            BorderBrush = borderHex == "transparent" ? Brushes.Transparent : UiKit.Brush(borderHex),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(8, 2),
                            Margin = new Thickness(4, 2),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock
                            {
                                Text = text,
                                FontSize = UiTokens.FontBody,
                                FontWeight = weight,
                                Foreground = UiKit.Brush(fgHex),
                                TextTrimming = TextTrimming.CharacterEllipsis,
                            },
                        };
                        return pill;
                    }),
                });
            }

            var filteredRows = matrix.Rows
                .Where(r => rowFilter switch
                {
                    "summary" => r.Kind == ShortlistMatrixRowKind.Summary,
                    "primary" => r.Kind == ShortlistMatrixRowKind.PrimaryAttribute,
                    "secondary" => r.Kind == ShortlistMatrixRowKind.SecondaryAttribute,
                    _ => true,
                })
                .Select(r => ToDisplayRow(r, matrix.Players))
                .ToList();

            ToolGrid.SetItems(grid, filteredRows);
        }

        void ShowFeedback(string message, bool isError = false)
        {
            exportFeedback.Text = message;
            exportFeedback.Foreground = UiKit.Brush(isError ? "#F87171" : "#34D399");
            exportFeedback.IsVisible = !string.IsNullOrEmpty(message);
            status.Text = message;
        }

        string ActiveMatrixTitle()
        {
            string baseTitle = Loc.T("Shortlist Comparison Matrix", "Ma trận so sánh cầu thủ");
            return bucketBox.SelectedItem is MatrixBucketOption opt ? $"{baseTitle} — {opt.Label}" : baseTitle;
        }

        static string SafeMatrixFileSlug(string roleCode)
        {
            var invalid = Path.GetInvalidFileNameChars();
            string cleaned = string.Concat(roleCode
                .Replace(' ', '-')
                .Replace("(", "")
                .Replace(")", "")
                .Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '-' : ch))
                .Trim('-');
            return string.IsNullOrWhiteSpace(cleaned) ? "role" : cleaned;
        }

        exportCsvBtn.Click += async (_, _) =>
        {
            if (currentMatrix.Players.Count == 0) return;
            try
            {
                var provider = TopLevel.GetTopLevel(root)?.StorageProvider ?? StorageProvider;
                var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Loc.T("Export Shortlist Matrix (CSV)", "Xuất Ma trận so sánh (CSV)"),
                    SuggestedFileName = $"shortlist-matrix-{SafeMatrixFileSlug(currentMatrix.Role.Code)}.csv",
                    DefaultExtension = "csv",
                    FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
                });
                if (file is null) return;
                string csv = ScoutingReportExport.ExportMatrixCsv(currentMatrix, CurrencySetting.Format, DateSetting.Format);
                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
                await writer.WriteAsync(csv);
                ShowFeedback(Loc.T("CSV exported", "Đã xuất CSV"));
            }
            catch (Exception ex)
            {
                ShowFeedback(Loc.F("Export failed: {0}", UserMessage.For(ex)), isError: true);
            }
        };

        exportMdBtn.Click += async (_, _) =>
        {
            if (currentMatrix.Players.Count == 0) return;
            try
            {
                var provider = TopLevel.GetTopLevel(root)?.StorageProvider ?? StorageProvider;
                var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Loc.T("Export Shortlist Matrix (Markdown)", "Xuất Ma trận so sánh (Markdown)"),
                    SuggestedFileName = $"shortlist-matrix-{SafeMatrixFileSlug(currentMatrix.Role.Code)}.md",
                    DefaultExtension = "md",
                    FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }],
                });
                if (file is null) return;
                string md = ScoutingReportExport.ExportMatrixMarkdown(currentMatrix, ActiveMatrixTitle(), CurrencySetting.Format, DateSetting.Format);
                await using var stream = await file.OpenWriteAsync();
                stream.SetLength(0);
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                await writer.WriteAsync(md);
                ShowFeedback(Loc.T("Markdown exported", "Đã xuất Markdown"));
            }
            catch (Exception ex)
            {
                ShowFeedback(Loc.F("Export failed: {0}", UserMessage.For(ex)), isError: true);
            }
        };

        copyMdBtn.Click += async (_, _) =>
        {
            if (currentMatrix.Players.Count == 0) return;
            try
            {
                var clipboard = TopLevel.GetTopLevel(root)?.Clipboard ?? Clipboard;
                if (clipboard is null) return;
                string md = ScoutingReportExport.ExportMatrixMarkdown(currentMatrix, ActiveMatrixTitle(), CurrencySetting.Format, DateSetting.Format);
                await clipboard.SetTextAsync(md);
                ShowFeedback(Loc.T("Markdown copied to clipboard", "Đã chép Markdown vào bộ nhớ tạm"));
            }
            catch (Exception ex)
            {
                ShowFeedback(Loc.T($"Copy failed: {UserMessage.For(ex)}", $"Sao chép thất bại: {UserMessage.For(ex)}"), isError: true);
            }
        };

        bucketBox.SelectionChanged += (_, _) =>
        {
            if (suppressEvents || bucketBox.SelectedItem is not MatrixBucketOption option) return;
            activePlayers = ResolveBucketPlayers(option);
            var style = (TacticalStyle)(styleBox.SelectedItem ?? initialStyle);
            var inferred = ShortlistMatrix.Build(activePlayers, null, null, style);
            suppressEvents = true;
            try { positionBox.SelectedItem = inferred.Position; }
            finally { suppressEvents = false; }
            PopulateRoles(inferred.Role);
            exportFeedback.IsVisible = false;
            RenderMatrix();
        };

        positionBox.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            PopulateRoles(null);
            RenderMatrix();
        };
        roleBox.SelectionChanged += (_, _) =>
        {
            if (!suppressEvents) RenderMatrix();
        };
        styleBox.SelectionChanged += (_, _) =>
        {
            if (!suppressEvents) RenderMatrix();
        };
        rowFilterBox.SelectionChanged += (_, _) =>
        {
            if (!suppressEvents) RenderMatrix();
        };

        void OnBucketsChanged() => Dispatcher.UIThread.Post(() =>
        {
            var currentKey = (bucketBox.SelectedItem as MatrixBucketOption)?.Key;
            PopulateBucketPicker(currentKey);
            if (bucketBox.SelectedItem is MatrixBucketOption opt && (opt.Key != "selection" || currentKey != "selection"))
                RenderMatrix();
        });
        void OnCurrencyChanged() => Dispatcher.UIThread.Post(RenderMatrix);

        ShortlistStore.Shared.Changed += OnBucketsChanged;
        CurrencySetting.Changed += OnCurrencyChanged;
        root.DetachedFromVisualTree += (_, _) =>
        {
            ShortlistStore.Shared.Changed -= OnBucketsChanged;
            CurrencySetting.Changed -= OnCurrencyChanged;
        };

        RenderMatrix();
        return root;
    }

    static MatrixDisplayRow ToDisplayRow(ShortlistMatrixRow row, IReadOnlyList<ShortlistPlayerColumn> players)
    {
        string groupTag = row.Kind switch
        {
            ShortlistMatrixRowKind.PrimaryAttribute => Loc.T("Primary", "Chính"),
            ShortlistMatrixRowKind.SecondaryAttribute => Loc.T("Secondary", "Phụ"),
            _ => "",
        };

        string sym = CurrencySetting.Current.Symbol;
        decimal rate = CurrencySetting.RatePerGbp;
        string caPerWageUnit = rate >= 1000m ? $"{sym}1M" : rate >= 100m ? $"{sym}100k" : $"{sym}1k";
        double caPerWageScale = rate >= 1000m ? 1000.0 / (double)rate : rate >= 100m ? 100.0 / (double)rate : 1.0 / (double)rate;

        string metricLabel = row.Attribute is { } attr
            ? ScoutingLabels.Attribute(attr)
            : row.Key switch
            {
                "RoleFit" => Loc.T("Role Fit", "Độ hợp vai trò"),
                "Familiarity" => Loc.T("Position Fit", "Độ quen vị trí"),
                "Age" => Loc.T("Age", "Tuổi"),
                "Wage" => Loc.T("Wage/wk", "Lương/tuần"),
                "AskingPrice" => Loc.T("Asking Price", "Giá đòi"),
                "CaPerWage" => Loc.T($"CA / {caPerWageUnit} Wage", $"CA / {caPerWageUnit} lương"),
                "Personality" => Loc.T("Personality", "Tính cách"),
                "BestRole" => Loc.T("Best Role", "Vai trò tốt nhất"),
                _ => Loc.S(row.Label),
            };

        var texts = new string[row.Cells.Count];
        for (int i = 0; i < row.Cells.Count; i++)
        {
            var cell = row.Cells[i];
            texts[i] = row.Key switch
            {
                "Wage" when cell.NumericValue is { } w => CurrencySetting.Format((long)w) + Loc.T("/wk", "/tuần"),
                "AskingPrice" when cell.NumericValue is { } ap => CurrencySetting.Format((long)ap),
                "CaPerWage" when cell.NumericValue is { } eff => (eff * caPerWageScale).ToString("0.00", CultureInfo.InvariantCulture),
                "Personality" => Loc.S(ScoutingMetrics.Personality(players[i].Player).Name),
                _ => cell.DisplayValue,
            };
        }

        return new MatrixDisplayRow(row, groupTag, metricLabel, texts, row.Cells.ToArray());
    }
}
