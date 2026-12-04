using System.Net;
using System.Reflection;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Fm27Editor.Core.Community;
using Fm27Editor.Core.Players;
using Fm27Editor.Core.Tests;

namespace Fm27Editor.App.Tests;

public class CommunityAndPolishTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    static bool WaitUntil(Func<bool> predicate, int timeoutMs = 5000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            bool ok = false;
            AvaloniaTestThread.Run(() => ok = predicate());
            if (ok) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    static string TacticListJson() => """
        {
          "documents": [
            {
              "name": "projects/p/databases/(default)/documents/tactics/t1",
              "fields": {
                "nickname": {"stringValue": "Alex"},
                "title": {"stringValue": "Gegenpress 4231"},
                "formation": {"stringValue": "4-2-3-1"},
                "style": {"stringValue": "HighPress"},
                "description": {"stringValue": "Aggressive front press"},
                "fmfName": {"stringValue": "press.fmf"},
                "authorUid": {"stringValue": "u1"},
                "createdAt": {"timestampValue": "2026-12-01T10:00:00Z"}
              }
            },
            {
              "name": "projects/p/databases/(default)/documents/tactics/t2",
              "fields": {
                "nickname": {"stringValue": "Sam"},
                "title": {"stringValue": "Tiki Taka Control"},
                "formation": {"stringValue": "4-3-3"},
                "style": {"stringValue": "Possession"},
                "description": {"stringValue": "Patient midfield control"},
                "authorUid": {"stringValue": "u2"},
                "createdAt": {"timestampValue": "2026-12-01T09:00:00Z"}
              }
            },
            {
              "name": "projects/p/databases/(default)/documents/tactics/t3",
              "fields": {
                "nickname": {"stringValue": "Alex"},
                "title": {"stringValue": "Direct Wing Counter"},
                "formation": {"stringValue": "4-4-2"},
                "style": {"stringValue": "CounterAttack"},
                "description": {"stringValue": "Fast balls down the wing"},
                "fmfName": {"stringValue": "counter.fmf"},
                "authorUid": {"stringValue": "u1"},
                "createdAt": {"timestampValue": "2026-12-01T08:00:00Z"}
              }
            }
          ]
        }
        """;

    [Fact]
    public void CommunityTacticsPanelFiltersBySearchFormationStyleFmfAndAuthor()
    {
        string stateDir = Path.Combine(Path.GetTempPath(), $"fm27-app-community-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stateDir);
        string statePath = Path.Combine(stateDir, "community.json");
        File.WriteAllText(statePath, """{"uid":"u1","refreshToken":"rt-1","nickname":""}""");

        bool postedComment = false;
        var handler = new StubHandler((req, _) =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("securetoken.googleapis.com", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"id_token":"tok-1","user_id":"u1","refresh_token":"rt-1","expires_in":"3600"}"""));
            if (uri.EndsWith("/tactics/t1/comments?pageSize=200&orderBy=createdAt", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"documents":[]}"""));
            if (uri.Contains(":commit", StringComparison.Ordinal))
            {
                postedComment = true;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"writeResults":[{}]}"""));
            }
            if (uri.Contains("/documents/tactics?", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, TacticListJson()));
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"));
        });

        MainWindow? main = null; Window? host = null; Control? panel = null; ListBox? list = null;
        try
        {
            using var client = new CommunityClient(new HttpClient(handler), "k", "p", statePath);
            AvaloniaTestThread.Run(() =>
            {
                main = new MainWindow();
                typeof(MainWindow).GetField("community", Private)!.SetValue(main, client);
                panel = (Control)typeof(MainWindow).GetMethod("CommunityTacticsPanel", Private)!
                    .Invoke(main, new object[] { (Action<string, TacticalStyle>)((_, _) => { }) })!;
                host = new Window { Content = panel, Width = 1100, Height = 800 };
                host.Show(); AvaloniaTestThread.RunJobs();
                list = panel.GetVisualDescendants().OfType<ListBox>().Single();
            });

            Assert.True(WaitUntil(() => list!.ItemsSource is IReadOnlyList<SharedTactic> { Count: 3 }));

            AvaloniaTestThread.Run(() =>
            {
                var boxes = panel!.GetVisualDescendants().OfType<TextBox>().ToArray();
                var nickname = boxes.Single(b => Equals(b.Watermark, "Your nickname"));
                var search = boxes.Single(b => Equals(b.Watermark, "Search title, author, notes…"));
                var combos = panel!.GetVisualDescendants().OfType<ComboBox>().ToArray();
                var formation = combos.Single(c => c.ItemsSource is string[] s && s.Contains("All formations"));
                var style = combos.Single(c => c.ItemsSource is object[] s && s.Contains("All styles"));
                var checks = panel!.GetVisualDescendants().OfType<CheckBox>().ToArray();
                var withFmf = checks.Single(c => Equals(c.Content, "With .fmf"));
                var myPosts = checks.Single(c => Equals(c.Content, "My posts"));

                string CountMessage() => panel!.GetVisualDescendants().OfType<TextBlock>()
                    .Select(t => t.Text ?? "").First(t => t.Contains("tactic(s)"));

                Assert.Contains("3 tactic(s)", CountMessage());

                search.Text = "wing";
                AvaloniaTestThread.RunJobs();
                Assert.Single(list!.ItemsSource!.Cast<SharedTactic>());
                Assert.Contains("1 of 3 tactic(s)", CountMessage());

                search.Text = "";
                AvaloniaTestThread.RunJobs();
                formation.SelectedItem = "4-3-3";
                Assert.Equal("t2", Assert.Single(list.ItemsSource!.Cast<SharedTactic>()).Id);

                formation.SelectedIndex = 0;
                style.SelectedItem = TacticalStyle.HighPress;
                Assert.Equal("t1", Assert.Single(list.ItemsSource!.Cast<SharedTactic>()).Id);

                style.SelectedIndex = 0;
                withFmf.IsChecked = true;
                Assert.Equal(["t1", "t3"], list.ItemsSource!.Cast<SharedTactic>().Select(t => t.Id));

                withFmf.IsChecked = false;
                myPosts.IsChecked = true;
                Assert.Equal(["t1", "t3"], list.ItemsSource!.Cast<SharedTactic>().Select(t => t.Id));

                myPosts.IsChecked = false;
                list.SelectedIndex = 0;
                AvaloniaTestThread.RunJobs();

                nickname.Text = "  UpdatedNick  ";
                var commentBox = panel!.GetVisualDescendants().OfType<TextBox>()
                    .Single(b => Equals(b.Watermark, "Write a comment or feedback on the rating…"));
                commentBox.Text = "Great tactic";
                var send = panel!.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Send"));
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });

            Assert.True(WaitUntil(() => postedComment));
            Assert.Equal("UpdatedNick", client.Nickname);
        }
        finally
        {
            AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); });
            try { Directory.Delete(stateDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CommunityTacticsPanelFilterPreservesCommentDraftForSelectedTactic()
    {
        string stateDir = Path.Combine(Path.GetTempPath(), $"fm27-app-draft-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stateDir);
        string statePath = Path.Combine(stateDir, "community.json");
        File.WriteAllText(statePath, """{"uid":"u1","refreshToken":"rt-1","nickname":"Alex"}""");

        int commentFetches = 0;
        var handler = new StubHandler((req, _) =>
        {
            string uri = req.RequestUri!.AbsoluteUri;
            if (uri.Contains("securetoken.googleapis.com", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"id_token":"tok-1","user_id":"u1","refresh_token":"rt-1","expires_in":"3600"}"""));
            if (uri.EndsWith("/tactics/t1/comments?pageSize=200&orderBy=createdAt", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref commentFetches);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, """{"documents":[]}"""));
            }
            if (uri.Contains("/documents/tactics?", StringComparison.Ordinal))
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, TacticListJson()));
            return Task.FromResult(JsonResponse(HttpStatusCode.OK, "{}"));
        });

        MainWindow? main = null; Window? host = null; Control? panel = null; ListBox? list = null;
        try
        {
            using var client = new CommunityClient(new HttpClient(handler), "k", "p", statePath);
            AvaloniaTestThread.Run(() =>
            {
                main = new MainWindow();
                typeof(MainWindow).GetField("community", Private)!.SetValue(main, client);
                panel = (Control)typeof(MainWindow).GetMethod("CommunityTacticsPanel", Private)!
                    .Invoke(main, new object[] { (Action<string, TacticalStyle>)((_, _) => { }) })!;
                host = new Window { Content = panel, Width = 1100, Height = 800 };
                host.Show(); AvaloniaTestThread.RunJobs();
                list = panel.GetVisualDescendants().OfType<ListBox>().Single();
            });

            Assert.True(WaitUntil(() => list!.ItemsSource is IReadOnlyList<SharedTactic> { Count: 3 }));

            TextBox? originalCommentBox = null;
            AvaloniaTestThread.Run(() =>
            {
                list!.SelectedIndex = 0;
                AvaloniaTestThread.RunJobs();
            });

            Assert.True(WaitUntil(() => commentFetches == 1 && panel!.GetVisualDescendants().OfType<TextBox>()
                .Any(b => Equals(b.Watermark, "Write a comment or feedback on the rating…"))));

            AvaloniaTestThread.Run(() =>
            {
                originalCommentBox = panel!.GetVisualDescendants().OfType<TextBox>()
                    .Single(b => Equals(b.Watermark, "Write a comment or feedback on the rating…"));
                originalCommentBox.Text = "Unsent comment draft";

                var search = panel!.GetVisualDescendants().OfType<TextBox>()
                    .Single(b => Equals(b.Watermark, "Search title, author, notes…"));
                search.Text = "Gegen";
                AvaloniaTestThread.RunJobs();

                Assert.Equal("t1", Assert.Single(list!.ItemsSource!.Cast<SharedTactic>()).Id);
                Assert.Equal("t1", (list.SelectedItem as SharedTactic)?.Id);

                var currentCommentBox = panel!.GetVisualDescendants().OfType<TextBox>()
                    .Single(b => Equals(b.Watermark, "Write a comment or feedback on the rating…"));
                Assert.Same(originalCommentBox, currentCommentBox);
                Assert.Equal("Unsent comment draft", currentCommentBox.Text);
            });

            Assert.Equal(1, commentFetches);
        }
        finally
        {
            AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); });
            try { Directory.Delete(stateDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void CommunityTacticsPanelDisplaysOfflineErrorVisibly()
    {
        string stateDir = Path.Combine(Path.GetTempPath(), $"fm27-app-offline-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stateDir);
        string statePath = Path.Combine(stateDir, "community.json");
        using var client = new CommunityClient(new HttpClient(new StubHandler((_, _) => throw new HttpRequestException("offline"))), "k", "p", statePath);

        MainWindow? main = null; Window? host = null; Control? panel = null;
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                main = new MainWindow();
                typeof(MainWindow).GetField("community", Private)!.SetValue(main, client);
                panel = (Control)typeof(MainWindow).GetMethod("CommunityTacticsPanel", Private)!
                    .Invoke(main, new object[] { (Action<string, TacticalStyle>)((_, _) => { }) })!;
                host = new Window { Content = panel, Width = 1100, Height = 800 };
                host.Show(); AvaloniaTestThread.RunJobs();
            });

            Assert.True(WaitUntil(() => panel!.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => (t.Text ?? "").Contains("Couldn't reach the community", StringComparison.Ordinal))));
        }
        finally
        {
            AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); });
            try { Directory.Delete(stateDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void SquadBuilderHasClubPosColumnsClearButtonsDebounceAndLibraryTab()
    {
        MainWindow? main = null; Window? host = null; Control? panel = null; DataGrid? grid = null; PlayerRecord? player = null;
        try
        {
            AvaloniaTestThread.Run(() =>
            {
                var world = new TestWorld();
                player = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase).Reload(TestWorld.Mainoo)!;
                main = new MainWindow();
                typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { player });
                panel = (Control)typeof(MainWindow).GetMethod("SquadBuilderPanel", Private)!.Invoke(main, new object?[] { player })!;
                host = new Window { Content = new ScrollViewer { Content = panel }, Width = 1200, Height = 900 };
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                grid = panel.GetVisualDescendants().OfType<DataGrid>().Single();
                var headers = grid.Columns.Select(c => c.Header?.ToString() ?? "").ToArray();
                Assert.Contains("Club", headers);
                Assert.Contains("Pos", headers);

                var tabs = panel.GetVisualDescendants().OfType<TabControl>().Single();
                Assert.Contains(tabs.Items.Cast<TabItem>(), t => Equals(t.Header, "Tactic library"));

                var buttons = panel.GetVisualDescendants().OfType<Button>().ToArray();
                Assert.Contains(buttons, b => Equals(b.Content, "Clear club"));
                var clearXi = buttons.Single(b => Equals(b.Content, "Clear XI"));
                Assert.False(clearXi.IsEnabled);

                var striker = panel.GetVisualDescendants().OfType<Canvas>().SelectMany(c => c.Children.OfType<Button>())
                    .Single(b => b.Content is Grid g && g.Children[0] is StackPanel token && string.Join("\n", token.Children.OfType<TextBlock>().Select(x => x.Text)) == "ST\nAF (A)");
                striker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                host.UpdateLayout();
            });

            Assert.True(WaitUntil(() => grid!.ItemsSource is System.Collections.IEnumerable items && items.Cast<object>().Any()));

            AvaloniaTestThread.Run(() =>
            {
                var first = grid!.ItemsSource!.Cast<object>().First();
                Assert.Equal(player!.ClubName, first.GetType().GetProperty("Club")!.GetValue(first));
                Assert.Equal(player.PositionSummary, first.GetType().GetProperty("Pos")!.GetValue(first));

                grid.SelectedIndex = 0;
                var putIn = panel!.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Put in position"));
                putIn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var clearXi = panel!.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "Clear XI"));
                Assert.True(clearXi.IsEnabled);
                clearXi.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(clearXi.IsEnabled);

                var nameFilter = panel!.GetVisualDescendants().OfType<TextBox>().Single(t => Equals(t.Watermark, "Player or club name…"));
                nameFilter.Text = "zzz-no-such-player";
                AvaloniaTestThread.RunJobs();
            });

            bool cleared = WaitUntil(() => grid!.ItemsSource is System.Collections.IEnumerable items && !items.Cast<object>().Any(), 2000);
            Assert.True(cleared, $"ItemsSource={(grid!.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().Count().ToString() ?? "null"}");
        }
        finally { AvaloniaTestThread.Run(() => { host?.Close(); main?.Close(); }); }
    }

    [Fact]
    public void ScoutReportUsesToolGridForAllPlayableRolesAndMetaLinkForSimilarPlayers()
    {
        AvaloniaTestThread.Run(() =>
        {
            var world = new TestWorld();
            var repo = new PlayerRepository(world.Memory, world.Profile, TestWorld.ModuleBase);
            var player = repo.Reload(TestWorld.Mainoo)!;
            var twin = new PlayerRecord
            {
                Address = player.Address + 0x1000,
                VtableRva = player.VtableRva,
                Id = player.Id + 1,
                FirstName = "Test",
                LastName = "Twin",
                Gender = player.Gender,
                CurrentAbility = player.CurrentAbility,
                PotentialAbility = player.PotentialAbility,
                Height = player.Height,
                HomeReputation = player.HomeReputation,
                CurrentReputation = player.CurrentReputation,
                WorldReputation = player.WorldReputation,
                RawAttributes = player.RawAttributes.ToArray(),
                AttributeScale = player.AttributeScale,
                Positions = player.Positions.ToArray(),
                Personality = player.Personality.ToArray(),
                Contract = player.Contract,
            };
            var main = new MainWindow();
            typeof(MainWindow).GetField("rows", Private)!.SetValue(main, new object[] { player, twin });
            var report = (Control)typeof(MainWindow).GetMethod("ScoutReportPanel", Private)!.Invoke(main, [player, new PlayerDraft(player)])!;
            var host = new Window { Width = 1400, Height = 900, Content = new ScrollViewer { Content = report } };
            try
            {
                host.Show(); AvaloniaTestThread.RunJobs(); host.UpdateLayout();

                var rolesGrid = report.GetVisualDescendants().OfType<DataGrid>().Single();
                var expectedFits = MainWindow.CompareRoles(player, TacticalStyle.Balanced, PlayerPosition.MidfielderCentral);
                var gridRows = rolesGrid.ItemsSource!.Cast<object>().ToArray();
                Assert.Equal(expectedFits.Count, gridRows.Length);
                Assert.StartsWith("★ ", gridRows[0].GetType().GetProperty("RoleLabel")!.GetValue(gridRows[0]) as string);

                var similarLinks = report.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("meta-link")).ToArray();
                Assert.Contains(similarLinks, b => Equals(b.Content, twin.DisplayName));

                // Selecting a different row in the ToolGrid switches the Position/Role pickers.
                var targetIndex = Array.FindIndex(gridRows, row =>
                    row.GetType().GetProperty("Fit")!.GetValue(row) is not null && !Equals(row, rolesGrid.SelectedItem));
                Assert.True(targetIndex >= 0);
                var pickedRow = gridRows[targetIndex];
                var pickedFit = pickedRow.GetType().GetProperty("Fit")!.GetValue(pickedRow)!;
                var pickedPos = (PlayerPosition)pickedFit.GetType().GetProperty("Position")!.GetValue(pickedFit)!;
                var pickedRole = (RoleDefinition)pickedFit.GetType().GetProperty("Role")!.GetValue(pickedFit)!;

                rolesGrid.SelectedIndex = targetIndex;
                AvaloniaTestThread.RunJobs();

                var combos = report.GetVisualDescendants().OfType<ComboBox>().ToArray();
                Assert.Contains(combos, c => Equals(c.SelectedItem, pickedPos));
                Assert.Contains(combos, c => Equals(c.SelectedItem, pickedRole));
            }
            finally { host.Close(); main.Close(); AvaloniaTestThread.RunJobs(); }
        });
    }
}
