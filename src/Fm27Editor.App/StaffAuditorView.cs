using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Fm27Editor.Core.Clubs;
using Fm27Editor.Core.Game;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.App;

public sealed partial class MainWindow
{
    sealed class MatrixAuditRow
    {
        public required TrainingCategoryAudit Audit { get; init; }
        public required string CategoryName { get; init; }
        public required string BestCoachName { get; init; }
        public required string StarsText { get; init; }
        public required string WorkloadText { get; init; }
        public required string StatusText { get; init; }
        public required string StatusForeground { get; init; }
        public required string StatusBackground { get; init; }
        public required string StatusBorder { get; init; }
        public required int StatusOrder { get; init; }
        public string? Tooltip { get; init; }
        public StaffRecord? PrimaryStaff => Audit.AssignedCoach ?? Audit.BestCoach;
    }

    sealed class ReplacementAuditRow
    {
        public required StaffReplacementCandidate Candidate { get; init; }
        public required string Name { get; init; }
        public required string InfoText { get; init; }
        public required string RatingText { get; init; }
        public required string AbilityText { get; init; }
        public required string ExpiresText { get; init; }
        public double SortScore { get; init; }
    }

    sealed record MarketTargetOption(string Label, TrainingCategory? Category, bool IsScout, bool IsPhysio)
    {
        public override string ToString() => Label;
    }

    sealed class StaffRecordRefComparer : IEqualityComparer<StaffRecord>
    {
        public static readonly StaffRecordRefComparer Instance = new();
        public bool Equals(StaffRecord? x, StaffRecord? y) => ReferenceEquals(x, y);
        public int GetHashCode(StaffRecord obj) => RuntimeHelpers.GetHashCode(obj);
    }

    Control BuildClubStaffAuditorView(ClubEntry club, IReadOnlyList<StaffRecord> clubStaff)
    {
        var culture = CultureInfo.InvariantCulture;
        GameSession? session = null;
        try
        {
            if (backend.Data?.Session is { } dataSession)
                session = dataSession;
            else if (backend.State.Status == ConnectionStatus.Connected)
                session = backend.Session;
        }
        catch
        {
            session = null;
        }

        var root = new StackPanel
        {
            Spacing = UiTokens.SpaceMd,
            Margin = new Thickness(UiTokens.SpaceMd, 0, 0, UiTokens.SpaceLg),
        };

        CancellationTokenSource? cts = null;
        int loadGeneration = 0;
        bool isDetached = false;
        bool isLoaded = false;
        bool isLoading = false;
        root.DetachedFromVisualTree += (_, _) =>
        {
            isDetached = true;
            isLoading = false;
            ++loadGeneration;
            try { cts?.Cancel(); } catch { }
            cts?.Dispose();
            cts = null;
        };

        if (session is null)
        {
            isLoaded = true;
            root.AttachedToVisualTree += (_, _) => isDetached = false;
            var offlineReport = StaffDepartmentAuditor.Audit(clubStaff, null, null);
            RenderStaffAuditBody(root, club, clubStaff, offlineReport, Loc.T("Unavailable", "Không khả dụng"), null, culture, () => isDetached);
            return root;
        }

        var cachedNations = nationCatalogue;

        root.AttachedToVisualTree += (_, _) =>
        {
            isDetached = false;
            if (!isLoaded && !isLoading)
                _ = LoadStaffAuditAsync();
        };

        root.Children.Add(ScreenLayout.Empty(
            Loc.T("Auditing backroom staff…", "Đang kiểm toán ban huấn luyện…"),
            Loc.T("Evaluating training star ratings, workloads, allowances, and scouting knowledge…", "Đang đánh giá sao huấn luyện, khối lượng công việc, định mức và hiểu biết tuyển trạch…")));

        _ = LoadStaffAuditAsync();
        return root;

        async Task LoadStaffAuditAsync()
        {
            if (isLoaded || isLoading || isDetached) return;
            isLoading = true;
            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            int gen = ++loadGeneration;
            try
            {
                var loaded = await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();

                    StaffAllowanceSnapshot? allowances = null;
                    string allowanceUnavailableReason = Loc.T("Unavailable", "Không khả dụng");
                    try
                    {
                        if (session.StaffAllowances.IsSupported)
                        {
                            allowances = session.StaffAllowances.ReadForClub(club.Address);
                            if (allowances is null)
                                allowanceUnavailableReason = Loc.T("Unavailable (AI-managed club)", "Không khả dụng (CLB do AI quản lý)");
                        }
                    }
                    catch (Exception ex) when (ex is MemoryAccessException or InvalidOperationException or StaleObjectException)
                    {
                        allowances = null;
                        allowanceUnavailableReason = Loc.T("Unavailable", "Không khả dụng");
                    }

                    token.ThrowIfCancellationRequested();
                    Dictionary<ulong, IReadOnlyList<StaffKnowledgeRow>>? knowledgeMap = null;
                    IReadOnlyList<Fm27Editor.Core.Nations.NationRecord>? loadedNations = null;
                    if (session.Profile.Staff is { KnowledgeHolder: not null, KnowledgeValue: not null } && session.Profile.Nation is not null)
                    {
                        try
                        {
                            var nations = cachedNations ?? [];
                            if (nations.Count == 0)
                            {
                                nations = session.Nations.LoadAll();
                                loadedNations = nations;
                            }
                            var readMap = new Dictionary<ulong, IReadOnlyList<StaffKnowledgeRow>>();
                            foreach (var staff in clubStaff)
                            {
                                token.ThrowIfCancellationRequested();
                                try
                                {
                                    readMap[staff.Address] = session.StaffKnowledge.Read(staff, nations);
                                }
                                catch (Exception ex) when (ex is MemoryAccessException or StaleObjectException)
                                {
                                }
                            }
                            knowledgeMap = readMap;
                        }
                        catch (Exception ex) when (ex is MemoryAccessException or InvalidOperationException or StaleObjectException)
                        {
                            knowledgeMap = null;
                        }
                    }

                    token.ThrowIfCancellationRequested();
                    var report = StaffDepartmentAuditor.Audit(clubStaff, allowances, knowledgeMap);
                    return (Report: report, Reason: allowanceUnavailableReason, Nations: loadedNations);
                }, token);

                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                if (nationCatalogue is null && loaded.Nations is not null)
                    nationCatalogue = loaded.Nations;

                isLoaded = true;
                root.Children.Clear();
                RenderStaffAuditBody(root, club, clubStaff, loaded.Report, loaded.Reason, session, culture, () => isDetached);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (isDetached || token.IsCancellationRequested || gen != loadGeneration) return;
                isLoaded = true;
                root.Children.Clear();
                root.Children.Add(ScreenLayout.Empty(
                    Loc.T("Staff audit failed", "Kiểm toán ban huấn luyện thất bại"),
                    UserMessage.For(ex)));
            }
            finally
            {
                if (gen == loadGeneration)
                    isLoading = false;
            }
        }
    }

    void RenderStaffAuditBody(
        StackPanel root,
        ClubEntry club,
        IReadOnlyList<StaffRecord> clubStaff,
        StaffAuditReport report,
        string allowanceUnavailableReason,
        GameSession? session,
        CultureInfo culture,
        Func<bool> isDetached)
    {
        var workloadByStaff = report.CoachWorkloads.ToDictionary(w => w.Coach, StaffRecordRefComparer.Instance);

        // Summary pills strip
        double avgStars = report.Categories.Count > 0 ? report.Categories.Average(c => c.AssignedStars) : 0.0;
        var summaryBar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceXs),
            Children =
            {
                UiKit.MetaPill(Loc.T($"Staff: {clubStaff.Count}", $"Nhân sự: {clubStaff.Count}")),
                UiKit.MetaPill(Loc.T($"Avg Stars: {avgStars.ToString("0.0", culture)} ★", $"Trung bình sao: {avgStars.ToString("0.0", culture)} ★"), highlight: avgStars >= 4.0),
                UiKit.MetaPill(Loc.T($"Bottlenecks (<3.5★): {report.BottleneckCategories.Count}", $"Điểm yếu (<3.5★): {report.BottleneckCategories.Count}"), highlight: report.BottleneckCategories.Count > 0),
                UiKit.MetaPill(Loc.T($"Overloaded Coaches: {report.OverloadedCoaches.Count}", $"HLV quá tải: {report.OverloadedCoaches.Count}"), highlight: report.OverloadedCoaches.Count > 0),
            },
        };
        root.Children.Add(summaryBar);

        // 1. 11-category Training Star Matrix
        var matrixRows = report.Categories.Select(cat =>
        {
            var assigned = cat.AssignedCoach;
            var best = cat.BestCoach;
            bool overloaded = assigned is not null && workloadByStaff.TryGetValue(assigned, out var w) && w.IsOverloaded;
            string assignedAreas = assigned is not null && workloadByStaff.TryGetValue(assigned, out var cw)
                ? string.Join(", ", cw.AssignedCategories.Select(c => ShortCategoryLabel(c)))
                : "";

            string workloadText = assigned is null
                ? Loc.T("Unassigned", "Chưa phân công")
                : $"{cat.AssignedCoachWorkload} {(cat.AssignedCoachWorkload == 1 ? Loc.T("area", "mảng") : Loc.T("areas", "mảng"))} ({assignedAreas})";
            if (assigned is not null && best is not null && !ReferenceEquals(assigned, best))
                workloadText = $"{assigned.DisplayName} · {workloadText}";

            string statusText;
            string fg;
            string bg;
            string border;
            int order;
            if (cat.IsBottleneck && overloaded)
            {
                statusText = Loc.T("Weak · Overload", "Yếu · Quá tải");
                fg = "#F87171"; bg = "#3A1822"; border = "#7F1D1D"; order = 0;
            }
            else if (cat.IsBottleneck)
            {
                statusText = Loc.T("Bottleneck", "Điểm yếu");
                fg = "#F87171"; bg = "#3A1822"; border = "#7F1D1D"; order = 1;
            }
            else if (overloaded)
            {
                statusText = Loc.T("Overloaded", "Quá tải");
                fg = "#FBBF24"; bg = "#332512"; border = "#78350F"; order = 2;
            }
            else
            {
                statusText = Loc.T("OK", "Đạt");
                fg = "#34D399"; bg = "#102B24"; border = "#065F46"; order = 3;
            }

            string? tip = best is not null && assigned is not null && !ReferenceEquals(best, assigned)
                ? Loc.T(
                    $"Best in club: {best.DisplayName} ({cat.BestStars.ToString("0.0", culture)} ★) | Optimal assigned: {assigned.DisplayName} ({cat.AssignedStars.ToString("0.0", culture)} ★)",
                    $"Tốt nhất CLB: {best.DisplayName} ({cat.BestStars.ToString("0.0", culture)} ★) | Phân công tối ưu: {assigned.DisplayName} ({cat.AssignedStars.ToString("0.0", culture)} ★)")
                : null;

            return new MatrixAuditRow
            {
                Audit = cat,
                CategoryName = LocalizedCategoryLabel(cat.Category),
                BestCoachName = best?.DisplayName ?? Loc.T("None", "Không có"),
                StarsText = $"{cat.AssignedStars.ToString("0.0", culture)} ★",
                WorkloadText = workloadText,
                StatusText = statusText,
                StatusForeground = fg,
                StatusBackground = bg,
                StatusBorder = border,
                StatusOrder = order,
                Tooltip = tip,
            };
        }).ToList();

        var matrixGrid = ToolGrid.Create();
        matrixGrid.SelectionMode = DataGridSelectionMode.Single;
        matrixGrid.ItemsSource = matrixRows;
        matrixGrid.Columns.Add(ToolGrid.StarText<MatrixAuditRow>("Category", r => r.CategoryName, 1.35, 160, "Training category", "#F1F5F9", bold: true));
        matrixGrid.Columns.Add(ToolGrid.StarText<MatrixAuditRow>("Best Coach", r => r.BestCoachName, 1.1, 120, "Highest-rated coach in the club for this category"));
        matrixGrid.Columns.Add(ToolGrid.Number<MatrixAuditRow>("Stars", r => r.StarsText, 76, "Optimal assigned training star rating (0.0–5.0)", r => r.Tooltip));
        matrixGrid.Columns.Add(ToolGrid.StarText<MatrixAuditRow>("Workload / Assigned Areas", r => r.WorkloadText, 1.6, 170, "Assigned coach workload and covered training categories"));
        matrixGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = ToolGrid.Header("Status", "Category audit status"),
            Width = new DataGridLength(116),
            CellTemplate = new FuncDataTemplate<MatrixAuditRow>((row, _) => new Border
            {
                Background = UiKit.Brush(row.StatusBackground),
                BorderBrush = UiKit.Brush(row.StatusBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = row.StatusText,
                    FontSize = UiTokens.FontCaption,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiKit.Brush(row.StatusForeground),
                    TextWrapping = TextWrapping.NoWrap,
                },
            }),
        });
        ToolGrid.EnableSort(matrixGrid, new Dictionary<string, Func<MatrixAuditRow, IComparable?>>
        {
            ["Category"] = r => r.CategoryName.ToLowerInvariant(),
            ["Best Coach"] = r => r.BestCoachName.ToLowerInvariant(),
            ["Stars"] = r => r.Audit.AssignedStars,
            ["Workload / Assigned Areas"] = r => r.Audit.AssignedCoachWorkload,
            ["Status"] = r => r.StatusOrder,
        });
        matrixGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && matrixGrid.SelectedItem is MatrixAuditRow row && row.PrimaryStaff is { } coach)
                OpenClubStaff(coach);
        };
        matrixGrid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && matrixGrid.SelectedItem is MatrixAuditRow row && row.PrimaryStaff is { } coach)
            {
                OpenClubStaff(coach);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        root.Children.Add(UiKit.Card(
            Loc.T("Training Star Matrix", "Ma trận sao huấn luyện"),
            new Border { Padding = new Thickness(UiTokens.SpaceSm), Child = matrixGrid }));

        // 2. Staff Allowance & Scouting Knowledge summary cards
        var allowanceCard = BuildAllowanceAndRoleCard(report, allowanceUnavailableReason);
        var knowledgeCard = BuildKnowledgeCard(report.Knowledge);
        root.Children.Add(UiKit.TwoColumnMasonry([(allowanceCard, 6), (knowledgeCard, 6)], gap: UiTokens.SpaceMd));

        // 3. Replacement Market Finder
        var marketCard = BuildReplacementMarketCard(club, report, session, culture, matrixGrid, isDetached);
        root.Children.Add(marketCard);
    }

    Control BuildAllowanceAndRoleCard(StaffAuditReport report, string allowanceUnavailableReason)
    {
        var stack = new StackPanel
        {
            Spacing = UiTokens.SpaceSm,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
        };

        var a = report.Allowances;
        var allowanceHeader = new TextBlock
        {
            Text = Loc.T("Department Headcounts & Extra Allowances", "Nhân sự theo bộ phận & Định mức bổ sung"),
            FontSize = UiTokens.FontBody,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextPrimary,
        };
        stack.Children.Add(allowanceHeader);

        if (!a.IsAvailable)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T($"Extra allowance slots: {allowanceUnavailableReason}", $"Định mức bổ sung: {allowanceUnavailableReason}"),
                FontSize = UiTokens.FontCaption,
                Foreground = UiKit.TextMuted,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var deptGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            ColumnSpacing = UiTokens.SpaceMd,
            RowSpacing = 4,
        };
        AddDeptRow(deptGrid, 0, Loc.T("Coaches", "Huấn luyện viên"), a.CoachesUsed, a.ExtraCoachesAllowed);
        AddDeptRow(deptGrid, 1, Loc.T("Physios", "Bác sĩ VLTL"), a.PhysiosUsed, a.ExtraPhysiosAllowed);
        AddDeptRow(deptGrid, 2, Loc.T("Sports Scientists", "Khoa học thể thao"), a.SportsScientistsUsed, a.ExtraSportsScientistsAllowed);
        AddDeptRow(deptGrid, 3, Loc.T("Perf. Analysts", "Phân tích hiệu suất"), a.PerformanceAnalystsUsed, a.ExtraPerformanceAnalystsAllowed);
        AddDeptRow(deptGrid, 4, Loc.T("Scouts", "Tuyển trạch viên"), a.ScoutsUsed, a.ExtraScoutsAllowed);
        AddDeptRow(deptGrid, 5, Loc.T("Rec. Analysts", "Phân tích tuyển trạch"), a.RecruitmentAnalystsUsed, a.ExtraRecruitmentAnalystsAllowed);
        stack.Children.Add(deptGrid);

        if (report.RoleCounts.Count > 0)
        {
            stack.Children.Add(new Border { Height = 1, Background = UiKit.BorderSubtle, Margin = new Thickness(0, 2) });
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T("Role Breakdown", "Chi tiết chức danh"),
                FontSize = UiTokens.FontBody,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiKit.TextPrimary,
            });
            var pills = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var role in report.RoleCounts)
            {
                string roleName = role.JobCode is { } code
                    ? CareerPlanLabels.Name(CareerPlanLabels.Jobs, code)
                    : Loc.T("Unassigned", "Chưa có chức danh");
                pills.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 5, 5),
                    Child = UiKit.MetaPill($"{roleName}: {role.Count}"),
                });
            }
            stack.Children.Add(pills);
        }

        return UiKit.Card("Staff Allowance & Roles", stack);

        static void AddDeptRow(Grid grid, int rowIndex, string label, int count, int? extraAllowed)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = new TextBlock
            {
                Text = label,
                FontSize = UiTokens.FontBody,
                Foreground = UiKit.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var used = new TextBlock
            {
                Text = $"{count}",
                FontSize = UiTokens.FontBody,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiKit.TextPrimary,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var extra = new TextBlock
            {
                Text = extraAllowed is { } ex ? $"+{ex} extra" : Loc.T("Unavailable", "Không khả dụng"),
                FontSize = UiTokens.FontCaption,
                Foreground = extraAllowed is > 0 ? UiKit.Brush("#C084FC") : UiKit.TextMuted,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(name, rowIndex); Grid.SetColumn(name, 0);
            Grid.SetRow(used, rowIndex); Grid.SetColumn(used, 1);
            Grid.SetRow(extra, rowIndex); Grid.SetColumn(extra, 2);
            grid.Children.Add(name);
            grid.Children.Add(used);
            grid.Children.Add(extra);
        }
    }

    Control BuildKnowledgeCard(ScoutingKnowledgeAudit knowledge)
    {
        var stack = new StackPanel
        {
            Spacing = UiTokens.SpaceSm,
            Margin = new Thickness(UiTokens.SpaceMd, UiTokens.SpaceSm),
        };

        if (!knowledge.IsAvailable)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T("Unavailable", "Không khả dụng"),
                FontSize = UiTokens.FontBody,
                Foreground = UiKit.TextMuted,
                TextWrapping = TextWrapping.Wrap,
            });
            return UiKit.Card("Scouting Knowledge Coverage", stack);
        }

        var topCovered = knowledge.CoveredNations.Where(n => n.BestKnowledge > 0).Take(10).ToList();
        stack.Children.Add(new TextBlock
        {
            Text = Loc.T($"Strong Nations (>=75%): {knowledge.StrongNationCount}", $"Quốc gia nắm rõ (>=75%): {knowledge.StrongNationCount}"),
            FontSize = UiTokens.FontBody,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiKit.TextPrimary,
        });

        if (topCovered.Count == 0)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Loc.T("No nation scouting knowledge recorded for current staff.", "Chưa ghi nhận dữ liệu hiểu biết quốc gia cho ban huấn luyện hiện tại."),
                FontSize = UiTokens.FontCaption,
                Foreground = UiKit.TextMuted,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        else
        {
            var pills = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var nation in topCovered)
            {
                string suffix = nation.BestStaffName is not null ? $" ({nation.BestStaffName})" : "";
                pills.Children.Add(new Border
                {
                    Margin = new Thickness(0, 0, 5, 5),
                    Child = UiKit.MetaPill($"{nation.Nation}: {nation.BestKnowledge}%{suffix}", highlight: nation.BestKnowledge >= StaffDepartmentAuditor.StrongNationThreshold),
                });
            }
            stack.Children.Add(pills);
        }

        stack.Children.Add(new Border { Height = 1, Background = UiKit.BorderSubtle, Margin = new Thickness(0, 2) });
        stack.Children.Add(new TextBlock
        {
            Text = knowledge.KeyNationGaps.Count == 0
                ? Loc.T("Key Football Nation Gaps: None", "Khoảng trống quốc gia trọng điểm: Không có")
                : Loc.T($"Key Nation Gaps (<40%): {string.Join(", ", knowledge.KeyNationGaps)}",
                        $"Quốc gia trọng điểm còn thiếu (<40%): {string.Join(", ", knowledge.KeyNationGaps)}"),
            FontSize = UiTokens.FontBody,
            Foreground = knowledge.KeyNationGaps.Count > 0 ? UiKit.Brush("#FCA5A5") : UiKit.Brush("#34D399"),
            TextWrapping = TextWrapping.Wrap,
        });

        return UiKit.Card("Scouting Knowledge Coverage", stack);
    }

    Control BuildReplacementMarketCard(
        ClubEntry club,
        StaffAuditReport report,
        GameSession? session,
        CultureInfo culture,
        DataGrid matrixGrid,
        Func<bool> isParentDetached)
    {
        var options = StaffDepartmentAuditor.AllCategories
            .Select(c => new MarketTargetOption(LocalizedCategoryLabel(c), c, false, false))
            .Concat([
                new MarketTargetOption(Loc.T("Scouts (Recruitment)", "Tuyển trạch viên"), null, true, false),
                new MarketTargetOption(Loc.T("Physios (Medical)", "Bác sĩ vật lý trị liệu"), null, false, true),
            ])
            .ToArray();

        var defaultCategory = report.BottleneckCategories.Count > 0
            ? report.BottleneckCategories[0].Category
            : StaffDepartmentAuditor.AllCategories[0];
        var defaultOption = options.First(o => o.Category == defaultCategory);

        var targetCombo = new ComboBox
        {
            ItemsSource = options,
            SelectedItem = defaultOption,
            MinWidth = 240,
            Height = UiTokens.ControlCompact,
            FontSize = UiTokens.FontControl,
        };

        var includeExpiring = new CheckBox
        {
            Content = Loc.T("Include expiring (<6m)", "Gồm sắp hết hạn (<6 tháng)"),
            IsChecked = false,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = UiTokens.FontBody,
            Foreground = UiKit.TextSecondary,
        };

        var openProfileButton = new Button
        {
            Content = Loc.T("Open Profile", "Mở hồ sơ"),
            Height = UiTokens.ControlCompact,
            MinHeight = UiTokens.ControlCompact,
            Padding = new Thickness(10, 0),
            FontSize = UiTokens.FontBody,
            IsEnabled = false,
        };

        var noteText = new TextBlock
        {
            FontSize = UiTokens.FontCaption,
            Foreground = UiKit.TextMuted,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var marketGrid = ToolGrid.Create();
        marketGrid.SelectionMode = DataGridSelectionMode.Single;
        marketGrid.Height = 300;
        marketGrid.Columns.Add(ToolGrid.StarText<ReplacementAuditRow>("Name", r => r.Name, 1.3, 140, "Staff name", "#F1F5F9", bold: true));
        marketGrid.Columns.Add(ToolGrid.StarText<ReplacementAuditRow>("Nat / Status", r => r.InfoText, 1.15, 120, "Nationality and current employment status"));
        marketGrid.Columns.Add(ToolGrid.Number<ReplacementAuditRow>("Rating", r => r.RatingText, 88, "Star rating or primary role score"));
        marketGrid.Columns.Add(ToolGrid.Number<ReplacementAuditRow>("CA / PA", r => r.AbilityText, 76, "Current Ability / Potential Ability"));
        marketGrid.Columns.Add(ToolGrid.Number<ReplacementAuditRow>("Expires", r => r.ExpiresText, 92, "Contract expiry or Free Agent"));
        ToolGrid.EnableSort(marketGrid, new Dictionary<string, Func<ReplacementAuditRow, IComparable?>>
        {
            ["Name"] = r => r.Name.ToLowerInvariant(),
            ["Nat / Status"] = r => r.InfoText.ToLowerInvariant(),
            ["Rating"] = r => r.SortScore,
            ["CA / PA"] = r => r.Candidate.Staff.CurrentAbility,
            ["Expires"] = r => r.Candidate.ContractExpires,
        });

        marketGrid.SelectionChanged += (_, _) =>
            openProfileButton.IsEnabled = marketGrid.SelectedItem is ReplacementAuditRow;

        marketGrid.DoubleTapped += (_, e) =>
        {
            if (UiKit.OnRow(e) && marketGrid.SelectedItem is ReplacementAuditRow row)
                OpenClubStaff(row.Candidate.Staff);
        };
        marketGrid.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && marketGrid.SelectedItem is ReplacementAuditRow row)
            {
                OpenClubStaff(row.Candidate.Staff);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        openProfileButton.Click += (_, _) =>
        {
            if (marketGrid.SelectedItem is ReplacementAuditRow row)
                OpenClubStaff(row.Candidate.Staff);
        };

        CancellationTokenSource? marketCts = null;
        int refreshToken = 0;
        bool marketLoaded = false;

        async void RefreshMarket()
        {
            marketLoaded = false;
            marketCts?.Cancel();
            marketCts?.Dispose();
            marketCts = new CancellationTokenSource();
            var ct = marketCts.Token;
            int token = ++refreshToken;

            if (isParentDetached()) return;
            if (targetCombo.SelectedItem is not MarketTargetOption selected) return;
            var allStaff = backend.Data?.Staff;
            if (allStaff is null || allStaff.Count == 0)
            {
                marketLoaded = true;
                ToolGrid.SetItems(marketGrid, Array.Empty<ReplacementAuditRow>());
                noteText.Text = Loc.T("Load Game data unavailable for global staff search.", "Chưa có dữ liệu nhân sự toàn cầu (hãy tải dữ liệu game).");
                return;
            }

            bool withExpiring = includeExpiring.IsChecked == true;
            DateOnly? snapshotDate = backend.Data?.GameDate;
            noteText.Text = withExpiring && session is not null
                ? Loc.T("Scanning expiring contracts…", "Đang quét hợp đồng sắp hết hạn…")
                : Loc.T("Searching replacement candidates…", "Đang tìm ứng viên thay thế…");

            IReadOnlyList<StaffReplacementCandidate> candidates;
            try
            {
                candidates = await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();

                    if (withExpiring && session is not null)
                    {
                        DateOnly? today = snapshotDate;
                        try { today ??= session.ReadGameDate(); } catch { }

                        var map = new Dictionary<ulong, DateOnly?>();
                        var employedPool = allStaff
                            .Where(s => s.Club is not null && s.Club.Address != club.Address && !s.Kind.Manager)
                            .OrderByDescending(s => ScoreForTarget(s, selected))
                            .Take(150)
                            .ToList();
                        foreach (var s in employedPool)
                        {
                            ct.ThrowIfCancellationRequested();
                            try { map[s.Address] = session.StaffContracts.Read(s)?.Expires; }
                            catch { }
                        }

                        var searchPool = allStaff
                            .Where(s => s.Club is null && !s.Kind.Manager)
                            .Concat(employedPool);
                        ct.ThrowIfCancellationRequested();
                        return QueryCandidates(searchPool, selected, club.Address, today, s => map.GetValueOrDefault(s.Address));
                    }

                    // Free-agent-only scan: avoid scanning employed world staff when expiring contracts are disabled.
                    var freePool = allStaff.Where(s => s.Club is null && !s.Kind.Manager);
                    ct.ThrowIfCancellationRequested();
                    return QueryCandidates(freePool, selected, club.Address, null, null);
                }, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                candidates = [];
            }

            if (isParentDetached() || ct.IsCancellationRequested || token != refreshToken) return;

            var rows = candidates.Select(c =>
            {
                string nat = c.Staff.Nationality?.DisplayName ?? "";
                string clubLabel = c.IsFreeAgent
                    ? Loc.T("Free Agent", "Tự do")
                    : c.Staff.Club?.DisplayName ?? "";
                string info = string.IsNullOrEmpty(nat) ? clubLabel : $"{nat} · {clubLabel}";
                string rating = selected.Category is not null
                    ? $"{c.Stars.ToString("0.0", culture)} ★"
                    : selected.IsScout
                        ? $"{c.Stars.ToString("0.0", culture)} ★ (JPA {c.Staff.Attribute(StaffAttribute.JudgingPlayerAbility)}/JPP {c.Staff.Attribute(StaffAttribute.JudgingPlayerPotential)})"
                        : $"{c.Stars.ToString("0.0", culture)} ★ (Phys {c.Staff.Attribute(StaffAttribute.Physiotherapy)})";
                string expires = c.IsFreeAgent
                    ? Loc.T("Free", "Tự do")
                    : c.ContractExpires is { } d
                        ? DateSetting.Format(d)
                        : "";
                return new ReplacementAuditRow
                {
                    Candidate = c,
                    Name = c.Staff.DisplayName,
                    InfoText = info,
                    RatingText = rating,
                    AbilityText = $"{c.Staff.CurrentAbility}/{c.Staff.PotentialAbility}",
                    ExpiresText = expires,
                    SortScore = c.Stars * 1000.0 + c.PrimaryScore,
                };
            }).ToList();

            marketLoaded = true;
            openProfileButton.IsEnabled = false;
            ToolGrid.SetItems(marketGrid, rows);
            noteText.Text = rows.Count == 0
                ? Loc.T("No matching candidates found.", "Không tìm thấy ứng viên phù hợp.")
                : Loc.T($"Showing top {rows.Count} candidates (double-click to open profile).", $"Hiển thị {rows.Count} ứng viên hàng đầu (nhấp đúp để mở hồ sơ).");
        }

        targetCombo.SelectionChanged += (_, _) => RefreshMarket();
        includeExpiring.IsCheckedChanged += (_, _) => RefreshMarket();
        matrixGrid.SelectionChanged += (_, _) =>
        {
            if (matrixGrid.SelectedItem is MatrixAuditRow row &&
                options.FirstOrDefault(o => o.Category == row.Audit.Category) is { } match &&
                !Equals(targetCombo.SelectedItem, match))
            {
                targetCombo.SelectedItem = match;
            }
        };

        RefreshMarket();

        var controls = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, UiTokens.SpaceSm),
            Children =
            {
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceSm, 0), Child = targetCombo },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceMd, 0), Child = includeExpiring },
                new Border { Margin = new Thickness(0, 0, UiTokens.SpaceMd, 0), Child = openProfileButton },
                noteText,
            },
        };

        var body = new StackPanel
        {
            Spacing = UiTokens.SpaceXs,
            Margin = new Thickness(UiTokens.SpaceSm),
            Children = { controls, marketGrid },
        };

        var card = UiKit.Card("Replacement Market Finder", body);
        card.DetachedFromVisualTree += (_, _) =>
        {
            ++refreshToken;
            try { marketCts?.Cancel(); } catch { }
            marketCts?.Dispose();
            marketCts = null;
        };
        card.AttachedToVisualTree += (_, _) =>
        {
            if (!marketLoaded)
                RefreshMarket();
        };
        return card;

        static double ScoreForTarget(StaffRecord s, MarketTargetOption target) => target.Category is { } cat
            ? TrainingRatings.Stars(s, cat) * 1000.0 + s.CurrentAbility
            : target.IsScout
                ? (s.Attribute(StaffAttribute.JudgingPlayerAbility) + s.Attribute(StaffAttribute.JudgingPlayerPotential)) * 100.0 + s.CurrentAbility
                : s.Attribute(StaffAttribute.Physiotherapy) * 100.0 + s.CurrentAbility;

        static IReadOnlyList<StaffReplacementCandidate> QueryCandidates(
            IEnumerable<StaffRecord> allStaff,
            MarketTargetOption target,
            ulong clubAddress,
            DateOnly? today,
            Func<StaffRecord, DateOnly?>? expiryLookup) =>
            target.Category is { } cat
                ? StaffDepartmentAuditor.FindReplacements(allStaff, cat, clubAddress, today, expiryLookup)
                : target.IsScout
                    ? StaffDepartmentAuditor.FindScoutReplacements(allStaff, clubAddress, today, expiryLookup)
                    : StaffDepartmentAuditor.FindPhysioReplacements(allStaff, clubAddress, today, expiryLookup);
    }

    static string LocalizedCategoryLabel(TrainingCategory category) => category switch
    {
        TrainingCategory.GoalkeepingShotStopping => Loc.T("GK - Shot Stopping", "TM - Cản phá"),
        TrainingCategory.GoalkeepingHandlingAndDistribution => Loc.T("GK - Handling & Distribution", "TM - Bắt bóng & Phát bóng"),
        TrainingCategory.DefendingTechnical => Loc.T("Defending - Technical", "Phòng ngự - Kỹ thuật"),
        TrainingCategory.DefendingTactical => Loc.T("Defending - Tactical", "Phòng ngự - Chiến thuật"),
        TrainingCategory.PossessionTactical => Loc.T("Possession - Tactical", "Kiểm soát bóng - Chiến thuật"),
        TrainingCategory.PossessionTechnical => Loc.T("Possession - Technical", "Kiểm soát bóng - Kỹ thuật"),
        TrainingCategory.AttackingTactical => Loc.T("Attacking - Tactical", "Tấn công - Chiến thuật"),
        TrainingCategory.AttackingTechnical => Loc.T("Attacking - Technical", "Tấn công - Kỹ thuật"),
        TrainingCategory.Strength => Loc.T("Strength", "Sức mạnh"),
        TrainingCategory.Quickness => Loc.T("Aerobic / Quickness", "Thể lực / Tốc độ"),
        TrainingCategory.SetPieces => Loc.T("Set Pieces", "Tình huống cố định"),
        _ => TrainingRatings.Label(category),
    };

    static string ShortCategoryLabel(TrainingCategory category) => category switch
    {
        TrainingCategory.GoalkeepingShotStopping => Loc.T("GK Shot", "TM Phản xạ"),
        TrainingCategory.GoalkeepingHandlingAndDistribution => Loc.T("GK Hand", "TM Bắt bóng"),
        TrainingCategory.DefendingTechnical => Loc.T("Def Tec", "PN Kỹ"),
        TrainingCategory.DefendingTactical => Loc.T("Def Tac", "PN Chiến"),
        TrainingCategory.PossessionTactical => Loc.T("Pos Tac", "KS Chiến"),
        TrainingCategory.PossessionTechnical => Loc.T("Pos Tec", "KS Kỹ"),
        TrainingCategory.AttackingTactical => Loc.T("Att Tac", "TC Chiến"),
        TrainingCategory.AttackingTechnical => Loc.T("Att Tec", "TC Kỹ"),
        TrainingCategory.Strength => Loc.T("Strength", "Sức mạnh"),
        TrainingCategory.Quickness => Loc.T("Quickness", "Tốc độ"),
        TrainingCategory.SetPieces => Loc.T("Set Pieces", "Cố định"),
        _ => category.ToString(),
    };
}
