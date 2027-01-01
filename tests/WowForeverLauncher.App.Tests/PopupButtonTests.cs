using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.Bots;
using WowForeverLauncher.Core.Client;
using WowForeverLauncher.Core.Server;
using WowForeverLauncher.Core.Settings;
using Xunit.Abstractions;

namespace WowForeverLauncher.App.Tests;

/// <summary>
/// The pop-ups in the main window's look (0.1.39) must work exactly as before (21 Nov 2026):
/// every button has to work. Every pop-up window is opened headless as the launcher opens it. Each of its buttons and text boxes is checked
/// before the window shows (the old look) and after (the new look): the same controls, the same Click handlers, the same read-only state.
/// Every button and box a player can see and use must take a click at its centre, so nothing of the new look lies over it. Clicks that
/// change nothing outside the window are pressed for real (Confirm yes/no, Untested builds Allow and Close); the server windows' real actions are pressed in HostWindowTests and by hand on the PC.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class PopupButtonTests(UiFixture ui, ITestOutputHelper output)
{
    /// <summary>
    /// Every window of the launcher but the main one, found in the program itself: a pop-up added later (the install window of 0.1.39) is
    /// tested without anyone listing it here.
    /// </summary>
    private static IReadOnlyList<string> PopupNames { get; } = typeof(FButton).Assembly.GetTypes()
        // ForeverWindow itself is the base every window is built on (the XAML windows name it), not a window the launcher opens
        .Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(ForeverWindow)) && t.Name != "MainWindow")
        .Select(t => t.FullName!["WowForeverLauncher.App.".Length..]).Order(StringComparer.Ordinal).ToList();

    public static TheoryData<string> Windows
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var name in PopupNames)
                data.Add(name);
            return data;
        }
    }

    /// <summary>The windows of 0.1.38 are all still found (a renamed namespace would otherwise drop them from the test unnoticed).</summary>
    [Fact]
    public void Every_known_popup_is_found()
    {
        string[] known =
        [
            "Server.ServerWindow", "Server.CreateAccountWindow", "Server.AddServerWindow", "Server.MySqlWindow", "Hosting.HostWindow",
            "Bots.AiServiceWindow", "Bots.RealmTypeWindow", "Bots.BotCountWindow", "Settings.GameSettingsWindow", "Settings.StartGameWindow",
            "Settings.DayNightWindow", "Client.UntestedWindow", "Client.ConfirmWindow", "Join.JoinWindow", "Setup.WelcomeWindow",
            "Setup.SetupWizardWindow", "Server.GmRightsWindow", "Server.PasswordWindow",
        ];
        Assert.Empty(known.Except(PopupNames));
        output.WriteLine("pop-ups tested: " + string.Join(", ", PopupNames));
    }

    // enabled is not compared: windows switch buttons on and off from what they find when they open (Start while the server is down)
    private sealed record Snapshot(string Name, string Kind, int Handlers, bool ReadOnly);

    [Theory]
    [MemberData(nameof(Windows))]
    public Task Every_button_and_box_still_works_in_the_new_look(string name) => ui.Run(async () =>
    {
        var window = Create(name);
        try
        {
            var before = Controls(window);
            Assert.NotEmpty(before);
            window.Show();
            for (var i = 0; i < 5; i++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(20);
            }
            var after = Controls(window);
            output.WriteLine($"{name}: {after.Count} controls");

            // the controls the window had before it showed keep their handlers and state: the restyle changes looks only (a window may add
            // controls when it opens; those are checked below like the rest)
            foreach (var (control, snapshot) in before)
                Assert.Equal(snapshot, after.Single(a => ReferenceEquals(a.Control, control)).Snapshot with { Name = snapshot.Name });
            // the new look: no old bevel button is left, every label is plain
            Assert.DoesNotContain(window.GetLogicalDescendants().OfType<FButton>(), b => b.Kind == BtnKind.Small);
            Assert.DoesNotContain(window.GetLogicalDescendants().OfType<OutlineText>(), t => t.Outlined);

            var problems = new List<string>();
            foreach (var (control, snapshot) in after)
            {
                if (!control.IsEffectivelyVisible || !control.IsEffectivelyEnabled || control.Bounds.Width < 2 || control.Bounds.Height < 2)
                    continue;
                // a button the player can see does something (a hidden one, like Save while the server folder is missing, need not)
                if (control is FButton && snapshot.Handlers == 0)
                    problems.Add($"{snapshot.Name}: no Click handler");
                var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
                if (centre is not { } p || p.X < 0 || p.Y < 0 || p.X > window.Bounds.Width || p.Y > window.Bounds.Height)
                {
                    problems.Add($"{snapshot.Name}: outside the window");
                    continue;
                }
                var top = window.GetInputElementsAt(p).FirstOrDefault();
                if (top is not Visual hit || !hit.GetSelfAndVisualAncestors().Contains(control))
                    problems.Add($"{snapshot.Name}: a click at its centre reaches {top?.GetType().Name ?? "nothing"}");
            }
            Assert.True(problems.Count == 0, $"{name}:\n" + string.Join("\n", problems));
            // Game files with a server folder: Save and Standard are there to press (hidden only while the folder is missing)
            if (name == "Settings.GameSettingsWindow")
                Assert.All(window.GetLogicalDescendants().OfType<FButton>().Where(b => b is not WinButton), b => Assert.True(b.IsEffectivelyVisible, b.Text));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Confirm_buttons_answer_yes_and_no() => ui.Run(async () =>
    {
        foreach (var (press, expected) in new[] { ("Yes", true), ("No", false) })
        {
            var window = (Window)Create("Client.ConfirmWindow");
            var owner = new Window();
            owner.Show();
            var answer = window.ShowDialog<bool>(owner);
            Dispatcher.UIThread.RunJobs();
            window.GetLogicalDescendants().OfType<FButton>().Single(b => b.Text == press).PerformClick();
            Assert.Equal(expected, await answer.WaitAsync(TimeSpan.FromSeconds(10)));
            owner.Close();
        }
    });

    [Fact]
    public Task Untested_builds_Allow_checks_the_number_and_Close_closes() => ui.Run(async () =>
    {
        var window = (Window)Create("Client.UntestedWindow");
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var box = window.GetLogicalDescendants().OfType<TextBox>().Single();
        box.Text = "abc";
        var buttons = window.GetLogicalDescendants().OfType<FButton>().Where(b => b.Text is { Length: > 0 }).ToList();
        buttons.Single(b => b.Text == Core.Localization.Localizer.Current.T("untested.add")).PerformClick();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        var texts = window.GetLogicalDescendants().OfType<OutlineText>().Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.Contains("abc", StringComparison.Ordinal));   // "abc" is not a build number: said, nothing written
        Assert.True(window.IsVisible);
        var closed = false;
        window.Closed += (_, _) => closed = true;
        buttons.Single(b => b.Text == Core.Localization.Localizer.Current.T("chat.close")).PerformClick();
        Dispatcher.UIThread.RunJobs();
        Assert.True(closed);
    });

    [Fact]
    public void The_known_builds_are_shown_as_a_range()
    {
        Assert.Equal("70532 - 70959 (3)", Client.UntestedWindow.KnownRange(["70959", "70532", "70888"]));
        Assert.Equal("70959", Client.UntestedWindow.KnownRange(["70959"]));
        Assert.Equal("", Client.UntestedWindow.KnownRange([]));
    }

    // ---- making the windows -------------------------------------------------------------------------------------------------

    /// <summary>The window as the launcher makes it, with settings and folders of the test and no service behind it.</summary>
    private Window Create(string name)
    {
        var type = typeof(FButton).Assembly.GetType("WowForeverLauncher.App." + name, throwOnError: true)!;
        if (type == typeof(Hosting.HostWindow))
            return new Hosting.HostWindow(new LauncherSettings(), new FakeTrust(), new FakeHosts());
        // a window the launcher opens with "new X()" is made that way (its real parts, on the test's empty settings); the others through the
        // constructor their Open method uses, with the parts given here
        // MySqlWindow's own "new MySqlWindow()" has no MySQL at all (the launcher never opens it so): it gets a MySQL folder of the test
        if (type != typeof(Server.MySqlWindow) && type.GetConstructor(Type.EmptyTypes) is { } plain)
            return (Window)plain.Invoke(null);
        var ctor = type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).OrderByDescending(c => c.GetParameters().Length).First();
        return (Window)ctor.Invoke(ctor.GetParameters().Select(Argument).ToArray());
    }

    private object? Argument(ParameterInfo p)
    {
        var t = p.ParameterType;
        if (t == typeof(string))
            return p.Name switch
            {
                "yes" => "Yes",
                "no" => "No",
                "root" => Directory.CreateDirectory(Path.Combine(ui.Home, "package")).FullName,   // the install window's unpacked package
                _ => p.Name ?? "",
            };
        if (t == typeof(int))
            return 16;
        if (t == typeof(double))
            return 32.0;
        if (t == typeof(bool))
            return false;
        if (t == typeof(LauncherSettings))
            return new LauncherSettings();
        if (t == typeof(ServerSettings))
            return new ServerSettings { ServerDir = TestServer() };
        if (t == typeof(BotPaths))
            return new BotPaths(Path.Combine(ui.Home, "bots"), Path.Combine(ui.Home, "server"), Path.Combine(ui.Home, "tools"));
        if (t == typeof(AiServicePick))
            return new AiServicePick();
        if (t == typeof(IConfEditor))
            return new LocalConfEditor(TestServer());   // the bot windows read and write the launcher's conf in a server folder of the test
        if (t == typeof(MySqlController))
        {
            var root = Path.Combine(ui.Home, "mysql-root");
            return new MySqlController(new MySqlLayout(root, Path.Combine(root, "mysql", "bin", "mysqld"), Path.Combine(root, "mysql", "bin", "mysqladmin"),
                Path.Combine(root, "config", "my.ini"), Path.Combine(root, "data"), Path.Combine(root, "data", "error.log"),
                Path.Combine(root, "data", "stderr.log"), MySqlLayout.DefaultPort));
        }
        if (t == typeof(BuildCatalog))
            return BuildCatalog.ForLauncher(ui.ConfigDir);
        if (t.IsInterface)
            return typeof(DispatchProxy).GetMethod(nameof(DispatchProxy.Create), 2, [])!.MakeGenericMethod(t, typeof(Nothing)).Invoke(null, null);
        if (Nullable.GetUnderlyingType(t) is not null || !t.IsValueType)
            return null;
        return Activator.CreateInstance(t);
    }

    /// <summary>A server folder of the test with an empty worldserver.conf and its conf.d, so the windows show their normal state.</summary>
    private string TestServer()
    {
        var server = Path.Combine(ui.Home, "server");
        Directory.CreateDirectory(Path.Combine(server, "worldserver.conf.d"));
        var conf = Path.Combine(server, "worldserver.conf");
        if (!File.Exists(conf))
            File.WriteAllText(conf, "[worldserver]\n");
        return server;
    }

    /// <summary>An interface that does nothing and answers with nothing (no conf file, no server).</summary>
    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var result = method?.ReturnType;
            if (result is null || result == typeof(void))
                return null;
            if (result == typeof(Task))
                return Task.CompletedTask;
            if (result.IsGenericType && result.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = result.GetGenericArguments()[0];
                var value = inner.IsValueType ? Activator.CreateInstance(inner) : null;
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [value]);
            }
            return result.IsValueType ? Activator.CreateInstance(result) : null;
        }
    }

    // ---- what is compared -----------------------------------------------------------------------------------------------------

    private static readonly FieldInfo? Handlers = typeof(Interactive).GetField("_eventHandlers", BindingFlags.Instance | BindingFlags.NonPublic);

    private static int ClickHandlers(FButton button)
    {
        Assert.True(Handlers is not null, "Avalonia keeps its event handlers elsewhere now: update ClickHandlers");
        if (Handlers!.GetValue(button) is not IDictionary all || !all.Contains(FButton.ClickEvent))
            return 0;
        return all[FButton.ClickEvent] is ICollection list ? list.Count : 0;
    }

    /// <summary>Every button and text box of the window, by position in the tree, with what must not change.</summary>
    private static List<(Control Control, Snapshot Snapshot)> Controls(Window window) =>
        window.GetLogicalDescendants().OfType<Control>().Where(c => c is FButton or TextBox)
            .Select((c, i) => (c, new Snapshot(
                $"#{i} {c.GetType().Name} \"{(c as FButton)?.Text ?? c.Name}\"",
                c.GetType().Name,
                c is FButton b ? ClickHandlers(b) : 0,
                c is TextBox { IsReadOnly: true })))
            .ToList();
}
