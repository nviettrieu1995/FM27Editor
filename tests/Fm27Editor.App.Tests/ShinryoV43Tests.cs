using Avalonia.Controls;
using Avalonia.LogicalTree;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Settings;

namespace Fm27Editor.App.Tests;

[Collection("Theme")]
public sealed class ShinryoV43Tests
{
    sealed class DictMemory : IProcessMemory
    {
        public readonly Dictionary<ulong, byte> Bytes = [];

        public void WriteBytes(ulong address, byte[] data)
        {
            for (int i = 0; i < data.Length; i++) Bytes[address + (ulong)i] = data[i];
        }

        public bool TryRead(ulong address, Span<byte> buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
                if (!Bytes.TryGetValue(address + (ulong)i, out buffer[i])) return false;
            return true;
        }

        public bool TryWrite(ulong address, ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) Bytes[address + (ulong)i] = data[i];
            return true;
        }
    }

    sealed class StubEditService(ChangeJournal journal) : IEditService
    {
        public IReadOnlyList<EditRecord> History => [];
        public PlayerRecord Apply(PlayerRecord player, FieldDescriptor<PlayerRecord> field, int value) => player;
        public PlayerRecord Undo(PlayerRecord player, FieldDescriptor<PlayerRecord> field, EditRecord record) => player;
        public void Execute(Action action) => action();
        public ChangeJournal? Journal => journal;
    }

    [Fact]
    public void UnsavedDialog_CanSaveFalse_hides_Save_button_and_CanSaveTrue_shows_it()
    {
        AvaloniaTestThread.Run(() =>
        {
            var background = new UnsavedDialog(canSave: false);
            var saveBtnBg = background.GetLogicalDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, Loc.S("Save")));
            var discardBtnBg = background.GetLogicalDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, Loc.S("Discard")));
            Assert.False(saveBtnBg.IsVisible);
            Assert.True(discardBtnBg.IsVisible);

            var active = new UnsavedDialog(canSave: true);
            var saveBtnActive = active.GetLogicalDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, Loc.S("Save")));
            Assert.True(saveBtnActive.IsVisible);
        });
    }

    [Fact]
    public void ShortcutsDialog_separates_F1_and_CtrlSlash_and_preserves_CtrlTab()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            main.Show();
            try
            {
                var tourHits = main.SearchUnifiedForTest("> tour");
                Assert.Contains(tourHits, h => h.Kind == "COMMAND" && h.Name.Contains("Tour", StringComparison.OrdinalIgnoreCase));

                main.ShowShortcutsDialog();
                var dlg = main.shortcutsWindow;
                Assert.NotNull(dlg);

                var texts = dlg!.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
                Assert.Contains("F1", texts);
                Assert.Contains("Ctrl+/", texts);
                Assert.Contains("Replay first-run tour", texts);
                Assert.Contains("Ctrl+Tab / Ctrl+Shift+Tab", texts);
                Assert.DoesNotContain(texts, t => t.Contains("⌘Tab", StringComparison.Ordinal));
            }
            finally
            {
                main.shortcutsWindow?.Close();
                main.Close();
            }
        });
    }

    [Fact]
    public void CompetitionDraft_preserves_UsesExtraOfficials_and_SeatedStadiumsOnly_on_restage()
    {
        var initial = CompetitionDraft.Empty with { UsesExtraOfficials = 1, SeatedStadiumsOnly = 0 };
        Assert.True(initial.Any);

        var restaged = new CompetitionDraft(
            "180",
            null,
            null, null, null, null, null, null,
            UsesExtraOfficials: initial.UsesExtraOfficials,
            SeatedStadiumsOnly: initial.SeatedStadiumsOnly);

        Assert.Equal("180", restaged.Reputation);
        Assert.Equal((byte)1, restaged.UsesExtraOfficials);
        Assert.Equal((byte)0, restaged.SeatedStadiumsOnly);
        Assert.True(restaged.Any);
    }

    [Fact]
    public void EditHistoryWindow_FilteredGroups_and_FormatExport_apply_pendingOnly_and_query_together()
    {
        AvaloniaTestThread.Run(() =>
        {
            var mem = new DictMemory();
            mem.WriteBytes(0x1000, [18]);
            mem.WriteBytes(0x1004, [20]);
            var journal = new ChangeJournal();
            using (journal.Begin("Player", "Mbappe", "Match 1", (addr, _) => addr == 0x1000 ? new ChangeLabel("Finishing", 1) : null))
            {
                journal.Record(0x1000, [10], [18]);
            }
            using (journal.Begin("Player", "Mbappe", "Match 2", (addr, _) => addr == 0x1004 ? new ChangeLabel("Pace", 1) : null))
            {
                journal.Record(0x1004, [12], [20]);
            }
            var undoneGroup = journal.Groups.First(g => g.Entries[0].Address == 0x1004);
            Assert.True(journal.Undo(undoneGroup.Entries[0], mem, out _));

            var win = new EditHistoryWindow(journal, mem, _ => { }, () => { }, new StubEditService(journal));
            try
            {
                // Querying "Pace" (undone) or "Match 2" with pendingOnly=true must exclude the undone group completely
                Assert.Empty(win.FilteredGroups("Pace", pendingOnly: true));
                Assert.Empty(win.FilteredGroups("Match 2", pendingOnly: true));
                Assert.Single(win.FilteredGroups("Pace", pendingOnly: false));
                Assert.Single(win.FilteredGroups("Match", pendingOnly: true));
                Assert.Single(win.FilteredGroups("Finishing", pendingOnly: true));

                string mdUndoneQuery = EditHistoryWindow.FormatExport(journal.Groups, csv: false, pendingOnly: true, query: "Pace");
                Assert.DoesNotContain("Finishing", mdUndoneQuery);
                Assert.DoesNotContain("Pace", mdUndoneQuery);

                string mdPendingQuery = EditHistoryWindow.FormatExport(journal.Groups, csv: false, pendingOnly: true, query: "Finishing");
                Assert.Contains("Finishing", mdPendingQuery);
                Assert.DoesNotContain("Pace", mdPendingQuery);
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void UiKit_OptionTabs_keepAlive_keeps_loan_page_mounted_across_tab_switches()
    {
        AvaloniaTestThread.Run(() =>
        {
            var saveLoan = new Button { Content = "Save loan" };
            var loanPage = new StackPanel { Children = { saveLoan } };
            var contractPage = new StackPanel { Children = { new TextBlock { Text = "Wage" } } };
            var tabs = UiKit.OptionTabs([("Loan", loanPage), ("Contract", contractPage)], selectedIndex: 0, keepAlive: true);

            var win = new Window { Width = 600, Height = 400, Content = tabs };
            win.Show();
            try
            {
                Assert.True(loanPage.IsVisible);
                Assert.False(contractPage.IsVisible);

                var buttons = tabs.GetLogicalDescendants().OfType<Button>().Where(b => b != saveLoan).ToArray();
                buttons[1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

                Assert.False(loanPage.IsVisible);
                Assert.True(contractPage.IsVisible);
                Assert.Contains(saveLoan, win.GetLogicalDescendants().OfType<Button>());
            }
            finally
            {
                win.Close();
            }
        });
    }

    [Fact]
    public void QuickFilter_preset_selection_clears_previous_shortlist_filter()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            main.Show();
            try
            {
                main.SetShortlistFilterForTest("starred");
                Assert.Equal("starred", main.ActiveShortlistIdForTest);

                var combo = main.QuickPresetComboForTest;
                Assert.True(combo.ItemCount > 1);
                combo.SelectedIndex = 1;

                Assert.Null(main.ActiveShortlistIdForTest);
            }
            finally
            {
                main.Close();
            }
        });
    }

    [Fact]
    public void Loc_ShinryoV43Keys_translate_cleanly_to_Vietnamese_with_no_duplicate_build_errors()
    {
        string langFile = Path.Combine(Path.GetTempPath(), $"fm27-v43-lang-{Guid.NewGuid():N}.txt");
        string? prevOverride = LanguageSetting.SettingPathOverride;
        var prevLang = LanguageSetting.Current;
        LanguageSetting.SettingPathOverride = langFile;
        try
        {
            LanguageSetting.Set(AppLanguage.Vietnamese);
            string[] keys =
            [
                "Replay Onboarding Tour",
                "Close window?",
                "You have unsaved changes. Close anyway?",
                "Close anyway",
                "Freeze Balance (Fixed)",
                "Freeze Balance (Floor)",
                "Unfreeze Balance",
                "All shortlists",
                "Multiple conditions",
                "Advanced filter…",
                "Clear search and all filters",
                "Reading clauses…",
                "{0}: applied to {1:N0} club(s)",
                "Key attributes",
                "Abilities & Attributes",
                "Profile & Relationships",
                "Contract & Transfers",
                "Hidden attributes & Personality",
                "Positions & Roles",
                "Shortcuts & Query Syntax (Ctrl+/)",
                "Keyboard Shortcuts & Query Syntax",
            ];
            foreach (string key in keys)
            {
                string localized = Loc.S(key);
                Assert.False(string.IsNullOrWhiteSpace(localized), key);
                Assert.NotEqual(key, localized);
            }
        }
        finally
        {
            LanguageSetting.Set(prevLang);
            LanguageSetting.SettingPathOverride = prevOverride;
            if (File.Exists(langFile)) File.Delete(langFile);
        }
    }

    [Fact]
    public void LiveLanguageSwitch_updates_Cards_WorkspaceTabs_Headings_and_MainWindow_EN_to_VI_to_EN()
    {
        AvaloniaTestThread.Run(() =>
        {
            string langFile = Path.Combine(Path.GetTempPath(), $"fm27-live-lang-{Guid.NewGuid():N}.txt");
            string? prevOverride = LanguageSetting.SettingPathOverride;
            var prevLang = LanguageSetting.Current;
            LanguageSetting.SettingPathOverride = langFile;
            LanguageSetting.Set(AppLanguage.English);

            var card = UiKit.Card("Key attributes", new TextBlock());
            var tabs = WorkspaceTabs.Create([new WorkspaceTabs.Page("Abilities & Attributes", () => new TextBlock(), "Ability")]);
            var heading = ScreenLayout.HeadingBound("Clubs");
            var hostWin = new Window { Content = new StackPanel { Children = { card, tabs, heading } } };
            MainWindow? main = null;
            try
            {
                hostWin.Show();
                main = new MainWindow();
                main.Show();

                Assert.Contains("KEY ATTRIBUTES", card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Abilities & Attributes", tabs.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));
                Assert.Contains("Clubs", heading.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Tools ▾", main.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));

                LanguageSetting.Set(AppLanguage.Vietnamese);
                Assert.Contains("CHỈ SỐ NỔI BẬT", card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Năng lực & Chỉ số", tabs.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));
                Assert.Contains("Câu lạc bộ", heading.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Công cụ ▾", main.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));
                Assert.Contains(main.GetLogicalDescendants().OfType<TextBox>(), tb => (tb.Watermark ?? "").Contains("Tên, ID, CLB"));

                LanguageSetting.Set(AppLanguage.English);
                Assert.Contains("KEY ATTRIBUTES", card.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Abilities & Attributes", tabs.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));
                Assert.Contains("Clubs", heading.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                Assert.Contains("Tools ▾", main.GetLogicalDescendants().OfType<Button>().Select(b => b.Content?.ToString()));
                Assert.Contains(main.GetLogicalDescendants().OfType<TextBox>(), tb => (tb.Watermark ?? "").Contains("Name, ID, club"));
            }
            finally
            {
                main?.Close();
                hostWin.Close();
                LanguageSetting.Set(prevLang);
                LanguageSetting.SettingPathOverride = prevOverride;
                if (File.Exists(langFile)) File.Delete(langFile);
            }
        });
    }

    [Fact]
    public void HighlightGroups_and_PlayerGroups_reflect_LanguageSetting_dynamically()
    {
        string langFile = Path.Combine(Path.GetTempPath(), $"fm27-dyn-lang-{Guid.NewGuid():N}.txt");
        string? prevOverride = LanguageSetting.SettingPathOverride;
        var prevLang = LanguageSetting.Current;
        LanguageSetting.SettingPathOverride = langFile;
        try
        {
            LanguageSetting.Set(AppLanguage.English);
            Assert.Equal("Technical", MainWindow.HighlightGroups[0].Title);
            Assert.Equal("Analysis & Scouting", Loc.S(MainWindow.PlayerGroups[1].Title));

            LanguageSetting.Set(AppLanguage.Vietnamese);
            Assert.Equal("Kỹ thuật", MainWindow.HighlightGroups[0].Title);
            Assert.Equal("Phân tích", Loc.S(MainWindow.PlayerGroups[1].Title));

            LanguageSetting.Set(AppLanguage.English);
            Assert.Equal("Technical", MainWindow.HighlightGroups[0].Title);
            Assert.Equal("Analysis & Scouting", Loc.S(MainWindow.PlayerGroups[1].Title));
        }
        finally
        {
            LanguageSetting.Set(prevLang);
            LanguageSetting.SettingPathOverride = prevOverride;
            if (File.Exists(langFile)) File.Delete(langFile);
        }
    }
}
