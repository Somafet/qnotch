using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shapes;
using System.Windows.Threading;
using QNotch.Core;
using QNotch.Modules;
using QNotch.Modules.Agents;
using QNotch.Modules.Ai;
using QNotch.Shell;
using QNotch.Theme;

/// <summary>The dot of the AI usage views (spec/ai-usage.md, In use): which sessions light it, through the two real modules, and where it is drawn.</summary>
internal static partial class ThemeChecks
{
    /// <summary>A shell that does nothing and answers nothing: no peek, so no sound either.</summary>
    public class NoShell : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }

    public static void InUse()
    {
        Application.Current.Resources["AccentBrush"] ??= System.Windows.Media.Brushes.CornflowerBlue; // run alone, nothing has set the accent
        using var window = new HwndSource(new HwndSourceParameters("QNotch in use check") { WindowStyle = 0 });
        InUseSessions(window);
        InUseWithoutAgents(window);
        foreach (var scale in new[] { 1, 1.5, 2 }) InUsePlace(scale);
    }

    static ModuleContext InUseContext(HwndSource window)
    {
        var store = new SettingsStore { ReadOnly = true };
        // Never this PC's own settings.
        store.Save("ai", new AiSettings());
        store.Save("agents", new AgentsConfig());
        store.Save("hotkeys", new ShortcutSettings());
        return new ModuleContext
        {
            Bus = new EventBus(Dispatcher.CurrentDispatcher), Dispatcher = Dispatcher.CurrentDispatcher, Settings = store, Cards = new(), Tabs = new(), SettingsSections = new(),
            Segments = new(), Search = new(), Shell = DispatchProxy.Create<IShell, NoShell>(), Hotkeys = null!, Shortcuts = new Shortcuts(new HotkeyService(window), store), Sounds = new(store),
        };
    }

    static AiState StartAi(ModuleContext ctx)
    {
        var ai = new AiModule();
        ai.Initialize(ctx);
        // No scan for apps: it would give them this PC's Alt+1 to Alt+6.
        ((Timer)typeof(AiModule).GetField("_startTimer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ai)!).Dispose();
        return ai.State;
    }

    static void InUseSessions(HwndSource window)
    {
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        var ctx = InUseContext(window);
        var agents = new AgentsModule();
        agents.Initialize(ctx);
        typeof(AgentsModule).GetField("_titlesPending", Private)!.SetValue(agents, true); // never reads the titles in this PC's own T3 Code and Codex files
        var board = (AgentsState)typeof(AgentsModule).GetField("_st", Private)!.GetValue(agents)!;
        var providers = StartAi(ctx).Providers;
        AiProviderItem claude = providers.Single(p => p.Id == "claude"), codex = providers.Single(p => p.Id == "codex");
        Require(claude.InUse && codex.InUse, "the AI module did not see the agents that worked before it started");

        var changes = 0;
        claude.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(AiProviderItem.InUse) ? 1 : 0;
        var published = 0;
        ctx.WorkingAgents.Changed += () => published++;
        void Is(bool claudeWorks, bool codexWorks, string when) =>
            Require(claude.InUse == claudeWorks && codex.InUse == codexWorks, $"{when}: Claude Code {claude.InUse}, Codex {codex.InUse}");
        var at = 0L;
        void Hook(string agent, string e, string session, string? type = null) => typeof(AgentsModule).GetMethod("Apply", Private)!
            .Invoke(agents, [new AgentEvent(agent, e, session, @"C:\code\" + session, null, type, null, 0, 0, ++at)]);
        void T3(params T3Session[] sessions) => typeof(AgentsModule).GetMethod("ApplyT3", Private)!.Invoke(agents, [sessions.ToList(), (nint)0]);
        T3Session Thread(string agent, AgentStatus status) => new("thread-" + agent, "native-" + agent, "run", agent, "Title", @"C:\code\t3", status, DateTime.UtcNow, "");

        board.Sessions.Clear();
        board.Raise();
        Is(false, false, "no session");

        Hook("claude", "SessionStart", "c1");
        Is(false, false, "a ready session");
        (changes, published) = (0, 0);
        Hook("claude", "UserPromptSubmit", "c1");
        Is(true, false, "a working Claude Code session");
        Hook("claude", "PostToolUse", "c1");
        Hook("claude", "UserPromptSubmit", "c2");
        board.Raise();
        Require(changes == 1 && published == 1, $"one start was told {published} times and shown {changes} times");
        Hook("claude", "Stop", "c1");
        Is(true, false, "one of two Claude Code sessions is done");
        Hook("claude", "Notification", "c2", "permission_prompt");
        Is(false, false, "a session that needs you and a done one");
        Hook("claude", "UserPromptSubmit", "c2");
        Is(true, false, "it was answered");
        Hook("claude", "SessionEnd", "c2");
        Is(false, false, "the last working session ended");
        Require(changes == 4, $"two starts and two stops were shown {changes} times");

        Hook("codex", "UserPromptSubmit", "x1");
        Is(false, true, "a working Codex session");
        Hook("codex", "Stop", "x1");
        Is(false, false, "it is done");

        T3(Thread("codex", AgentStatus.Working));
        Is(false, true, "a T3 Code session that runs Codex");
        T3(Thread("codex", AgentStatus.NeedsYou), Thread("claude", AgentStatus.Working));
        Is(true, false, "T3 Code: Codex needs you, Claude Code works");
        T3(Thread("codex", AgentStatus.Done), Thread("claude", AgentStatus.Done), Thread("opencode", AgentStatus.Working));
        Is(false, false, "T3 Code: both done, another agent works");
        T3();
        Is(false, false, "T3 Code closed");
    }

    static void InUseWithoutAgents(HwndSource window)
    {
        var ctx = InUseContext(window);
        var state = StartAi(ctx); // the Agents module is never made
        Require(state.Providers.Count == 2 && state.Providers.All(p => !p.InUse), "a dot without the Agents module");
        foreach (var view in new[] { ctx.Tabs.Find("ai")!.Factory(), ctx.Cards.Find("ai-usage")!.Factory() })
        {
            AtScale(view, null, 1);
            Require(Dots(view).Length == 0 && Descendants(view).OfType<TextBlock>().Any(t => t.Text == "Claude Code"), $"{view.GetType().Name} without the Agents module");
        }
    }

    static InUseDot[] Dots(FrameworkElement view) => [.. Descendants(view).OfType<InUseDot>().Where(d => d.Visibility == Visibility.Visible)];

    static void InUsePlace(double scale)
    {
        foreach (var status in Enum.GetValues<UsageStatus>())
            foreach (var account in new[] { null, "Work", "An account with a name that is much too long for the row" })
                foreach (var tab in new[] { true, false })
                {
                    var where = $"{(tab ? "the provider card" : "the Usage card")} at {scale}x, {status}, {(account is null ? "one account" : $"account \"{account}\"")}";
                    AiAccount[] accounts = account is null ? [] : [new("claude", account, ""), new("claude:b", "Other", "")];
                    AiProviderItem Item(bool inUse) => new("claude", "Claude Code")
                    { Accounts = accounts, Account = accounts.FirstOrDefault(), Status = status, InUse = inUse, HeadlineText = "42%", Plan = "Max", UpdatedText = "Updated 17:15" };
                    // What the dot follows: the picker where it stands in for the name, on the Usage card; the name on the tab, which has both.
                    (FrameworkElement View, FrameworkElement Name, Rect At) Show(bool inUse)
                    {
                        var state = new AiState { HasProviders = true };
                        state.Providers.Add(Item(inUse));
                        FrameworkElement view = tab ? new AiTab(null!) { Width = 712 } : new AiUsageCard(null!) { Width = 188 };
                        (view.DataContext, view.HorizontalAlignment, view.VerticalAlignment) = (state, HorizontalAlignment.Left, VerticalAlignment.Top);
                        AtScale(view, null, scale);
                        FrameworkElement name = tab || account is null ? Descendants(view).OfType<TextBlock>().Single(t => t.Text == "Claude Code" && t.Visibility == Visibility.Visible)
                            : Descendants(view).OfType<ComboBox>().Single(c => c.Visibility == Visibility.Visible);
                        // The line of the words, at the top of a box that may be stretched to a taller neighbor's height.
                        var line = new Size(name.ActualWidth, name.DesiredSize.Height - name.Margin.Top - name.Margin.Bottom);
                        return (view, name, name.TransformToAncestor(view).TransformBounds(new Rect(line)));
                    }
                    var (idle, _, before) = Show(false);
                    Require(Dots(idle).Length == 0, $"{where}: a dot while nothing works");
                    var (view, name, at) = Show(true);
                    var dot = Dots(view).Single();
                    var circle = Descendants(dot).OfType<Ellipse>().Single();
                    var drawn = circle.TransformToAncestor(view).TransformBounds(new Rect(circle.RenderSize));
                    // Rounding to whole pixels may take or add one at a scale of 1.5.
                    Require(Math.Abs(drawn.Width - 6) * scale <= 1 && Math.Abs(drawn.Width - drawn.Height) < 0.01, $"{where}: the dot is {drawn.Width:0.##} x {drawn.Height:0.##}");
                    Require(circle.Fill == view.FindResource("AccentBrush"), $"{where}: the dot is not in the accent color");
                    var off = (drawn.Top + drawn.Bottom - at.Top - at.Bottom) / 2;
                    Require(Math.Abs(off) * scale <= 0.55, $"{where}: the dot is {off:+0.00;-0.00} from the middle of the name's line");
                    Require(Math.Abs(drawn.Left - at.Right - 6) * scale <= 1.05, $"{where}: the dot is {drawn.Left - at.Right:0.##} after the name");
                    Require(at.TopLeft == before.TopLeft && at.Height == before.Height, $"{where}: the dot moved the name from {before} to {at}");
                    var percent = tab ? null : Descendants(view).OfType<TextBlock>().Single(t => t.Text == "42%");
                    Require(percent is null || drawn.Right <= percent.TransformToAncestor(view).Transform(new Point()).X, $"{where}: the dot runs into the percentage");
                    var peer = UIElementAutomationPeer.CreatePeerForElement(dot);
                    Require(peer.GetName() == "In use" && peer.GetAutomationId() == "ai-in-use" && dot.ToolTip as string == "In use", $"{where}: what assistive technology gets");
                }
    }
}
