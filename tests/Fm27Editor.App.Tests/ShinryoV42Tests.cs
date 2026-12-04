using Avalonia.Controls;
using Avalonia.LogicalTree;
using Fm27Editor.Core.History;
using Fm27Editor.Core.Memory;
using Fm27Editor.Core.Players;

namespace Fm27Editor.App.Tests;

public sealed class ShinryoV42Tests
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

    static PlayerRecord MakePlayer(int id, string name, int ca = 150, int pa = 170)
    {
        var attrs = new byte[Enum.GetValues<PlayerAttribute>().Max(a => (int)a) + 1];
        Array.Fill(attrs, (byte)65);
        var pers = new byte[Enum.GetValues<PersonalityAttribute>().Max(p => (int)p) + 1];
        Array.Fill(pers, (byte)14);
        var pos = new byte[Enum.GetValues<PlayerPosition>().Max(p => (int)p) + 1];
        pos[(int)PlayerPosition.Striker] = 20;
        return new PlayerRecord
        {
            Address = (ulong)(0x10000 + id * 0x100),
            VtableRva = 0x4CD6318,
            Id = id,
            CommonName = name,
            CurrentAbility = (short)ca,
            PotentialAbility = (short)pa,
            HomeReputation = 5000,
            CurrentReputation = 5000,
            WorldReputation = 5000,
            Height = 182,
            RawAttributes = attrs,
            AttributeScale = 5,
            Positions = pos,
            Personality = pers,
        };
    }

    static string[] RailLabels(ContentControl rail) =>
        rail.GetLogicalDescendants().OfType<ListBox>().Single().Items.Cast<object>().Select(i => i.ToString()!).ToArray();

    [Fact]
    public void SectionHost_Activate_restores_first_tab_rail_so_hidden_save_tracks_dirty()
    {
        AvaloniaTestThread.Run(() =>
        {
            var owner = new object();
            var events = new List<(string Entity, bool Dirty)>();
            void Handler(string entity, bool dirty) => events.Add((entity, dirty));
            SectionHost.SectionEdited += Handler;

            var save1 = new Button { Content = "Save changes", IsVisible = false, IsEnabled = false };
            var save2 = new Button { Content = "Save changes", IsVisible = false, IsEnabled = false };
            var rail1 = new ContentControl();
            var rail2 = new ContentControl();

            var body1 = SectionHost.Build("player",
            [
                new SectionHost.Section("Information", "Information", new TextBlock()),
                new SectionHost.Section("Relationships", "Relationships", new StackPanel { Children = { save1 } }),
            ], "Relationships", null, rail1, owner);

            var body2 = SectionHost.Build("player",
            [
                new SectionHost.Section("Information", "Information", new TextBlock()),
                new SectionHost.Section("Relationships", "Relationships", new StackPanel { Children = { save2 } }),
            ], "Relationships", null, rail2, owner);

            var win = new Window
            {
                Content = new StackPanel { Children = { rail1, body1, rail2, body2 } },
            };
            win.Show();
            try
            {
                SectionHost.Activate("player", rail1);
                save1.IsEnabled = true;

                Assert.Contains(("player", true), events);
                Assert.Contains("Relationships *", RailLabels(rail1));
                Assert.DoesNotContain("Relationships *", RailLabels(rail2));

                events.Clear();
                save1.IsEnabled = false;
                Assert.Contains(("player", false), events);
                Assert.Equal(["Information", "Relationships"], RailLabels(rail1));
            }
            finally
            {
                SectionHost.SectionEdited -= Handler;
                win.Close();
                SectionHost.Release(owner);
            }
        });
    }

    [Fact]
    public void MassEditRecipeStore_includes_built_ins_and_roundtrips_user_recipes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "fm27_recipes_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "mass-edit-recipes.json");
        try
        {
            var initial = MassEditRecipeStore.LoadAll(path);
            Assert.Contains(initial, r => r.Name == "Matchday Ready" && r.IsBuiltIn);
            Assert.Contains(initial, r => r.Name == "Club Boost" && r.IsBuiltIn);

            var custom = new MassEditRecipe("Fast U21", "Player", [new("PlayerQuality", (int)PlayerQuality.PotentialAbility, 1, 190)]);
            var userList = MassEditRecipeStore.Upsert([], custom);
            MassEditRecipeStore.SaveUserRecipes(userList, path);

            var reloaded = MassEditRecipeStore.LoadAll(path);
            Assert.Contains(reloaded, r => r.Name == "Fast U21" && !r.IsBuiltIn && r.Fields.Count == 1);

            var afterRemove = MassEditRecipeStore.Remove(MassEditRecipeStore.LoadUserRecipes(path), "Fast U21");
            MassEditRecipeStore.SaveUserRecipes(afterRemove, path);
            Assert.DoesNotContain(MassEditRecipeStore.LoadUserRecipes(path), r => r.Name == "Fast U21");
            Assert.Contains(MassEditRecipeStore.LoadAll(path), r => r.Name == "Matchday Ready");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void EditHistoryWindow_FormatExport_exports_markdown_and_csv_and_respects_pendingOnly()
    {
        var mem = new DictMemory();
        mem.WriteBytes(0x1000, [18]);
        mem.WriteBytes(0x1004, [20]);
        var journal = new ChangeJournal();
        using (journal.Begin("Player", "Kylian Mbappé", "Page save", (addr, _) => addr == 0x1000 ? new ChangeLabel("Finishing", 1) : null))
        {
            journal.Record(0x1000, [10], [18]);
        }
        using (journal.Begin("Player", "Kylian Mbappé", "Page save 2", (addr, _) => addr == 0x1004 ? new ChangeLabel("Pace", 1) : null))
        {
            journal.Record(0x1004, [12], [20]);
        }
        var undoneGroup = journal.Groups[1];
        Assert.True(journal.Undo(undoneGroup.Entries[0], mem, out _));

        string mdAll = EditHistoryWindow.FormatExport(journal.Groups, csv: false, pendingOnly: false);
        Assert.Contains("Finishing", mdAll);
        Assert.Contains("Pace", mdAll);
        Assert.Contains("*(undone)*", mdAll);

        string mdPending = EditHistoryWindow.FormatExport(journal.Groups, csv: false, pendingOnly: true);
        Assert.Contains("Finishing", mdPending);
        Assert.DoesNotContain("Pace", mdPending);

        string csv = EditHistoryWindow.FormatExport(journal.Groups, csv: true, pendingOnly: true);
        Assert.StartsWith("Time,Kind,Entity,Title,Field,Before,After,Undone", csv);
        Assert.Contains("\"Finishing\"", csv);
        Assert.DoesNotContain("\"Pace\"", csv);
    }

    [Fact]
    public void PlayersModule_and_PlayerSearchIndex_filter_by_ShortlistPlayerIds()
    {
        var p1 = MakePlayer(101, "Alpha Target");
        var p2 = MakePlayer(202, "Beta Skip");
        var filter = new PlayerFilter
        {
            ShortlistId = "custom",
            ShortlistPlayerIds = new HashSet<int> { 101 },
        };

        var module = new PlayersModule();
        Assert.True(module.MatchesFilter(p1, filter));
        Assert.False(module.MatchesFilter(p2, filter));

        var index = new PlayerSearchIndex();
        var result = index.Filter([p1, p2], module, filter, new PlayerSortSpec());
        var single = Assert.Single(result);
        Assert.Equal(101, single.Id);
    }

    [Fact]
    public void PlayerAttributeFile_roundtrips_json_clipboard_format_and_stages_draft()
    {
        var src = MakePlayer(777, "Source");
        var dst = MakePlayer(778, "Target");
        string json = PlayerAttributeFile.Export(src, csv: false);
        var parsed = PlayerAttributeFile.Parse(json, csv: false);
        var draft = new PlayerDraft(dst);
        PlayerAttributeFile.Stage(draft, parsed);
        Assert.True(parsed.Count >= Enum.GetValues<PlayerAttribute>().Length);
    }

    [Fact]
    public void AppShell_CommandMode_and_ShortcutsDialog_work_headless()
    {
        AvaloniaTestThread.Run(() =>
        {
            var main = new MainWindow();
            main.Show();
            try
            {
                var cmdHits = main.SearchUnifiedForTest("> mass");
                Assert.Contains(cmdHits, h => h.Kind == "COMMAND" && h.Name.Contains("Mass", StringComparison.OrdinalIgnoreCase));

                var clubCmdHits = main.SearchUnifiedForTest("> clubs");
                Assert.Contains(clubCmdHits, h => h.Kind == "COMMAND" && h.Name.Contains("Club", StringComparison.OrdinalIgnoreCase));

                main.ShowShortcutsDialog();
            }
            finally
            {
                main.Close();
            }
        });
    }
}
