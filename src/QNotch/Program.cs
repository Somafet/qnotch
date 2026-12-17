using System.Runtime.CompilerServices;
using QNotch.Modules;
using QNotch.Shell.Diagnostics;

namespace QNotch;

/// <summary>
/// Entry point. A command line verb (<see cref="ModuleList.Verbs"/>, for example <c>QNotch.exe notify</c>) runs and exits before any
/// WPF type loads, so scripts and hooks pay only the runtime start. Everything else starts the app.
/// </summary>
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && ModuleList.Verbs.TryGetValue(args[0], out var verb)) return verb(args[1..]);
        if (args.Length > 0 && args[0] == "debug") return DebugCli.Run(args[1..]); // the shell's own verb: the debug channel client
        var diag = DiagnosticOptions.Parse(args);
        if (diag.RunsOnce && Refusal(diag) is { } refusal) { Console.Error.WriteLine(refusal); return 2; } // first: a refused run leaves nothing behind
        // Set before Paths loads. --data-dir replaces the data root and wins over QNOTCH_DATA_DIR (inherited by --restart); without either,
        // --snapshot, --smoke-test and --measure get a fresh temporary root, deleted when they exit.
        string? temp = null;
        if (diag.DataDir is { } dataDir) Environment.SetEnvironmentVariable("QNOTCH_DATA_DIR", dataDir);
        else if (diag.RunsOnce && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("QNOTCH_DATA_DIR")))
            Environment.SetEnvironmentVariable("QNOTCH_DATA_DIR", temp = Path.Combine(Path.GetTempPath(), $"qnotch-{diag.Mode.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}"));
        // A smoke run starts its own pipes and child processes: without QNOTCH_INSTANCE they would share a normal instance's names.
        if (diag.Mode == DiagnosticMode.SmokeTest && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("QNOTCH_INSTANCE")))
            Environment.SetEnvironmentVariable("QNOTCH_INSTANCE", $"smoke-{Environment.ProcessId}");
        // The interface language is fixed for the whole run, before any text is built (spec/localization.md).
        // Render-and-exit runs show English, or --language for a snapshot or smoke test, so their checks see fixed text.
        var rendersViews = diag.Mode is DiagnosticMode.Snapshot or DiagnosticMode.SmokeTest;
        Core.L.Init(Core.L.SavedPreference(), rendersViews ? diag.Language ?? "en" : diag.RunsOnce ? "en" : null);
        try { return RunApp(); }
        finally { if (temp is not null) DeleteTemp(temp); }
    }

    /// <summary>Why a render-and-exit run cannot start: a language or style it does not know. Null when it can.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)] // keeps the style types out of Main's JIT
    static string? Refusal(DiagnosticOptions diag)
    {
        if (diag.Mode != DiagnosticMode.Measure && diag.Language is { } asked && !Core.L.Codes.Contains(asked, StringComparer.OrdinalIgnoreCase))
            return $"--language: unknown language '{asked}'. Known: {string.Join(", ", Core.L.Codes)}";
        if (diag.Style is { } look && !Core.SurfaceStyles.Ids.Contains(look))
            return $"--style: unknown style '{look}'. Known: {string.Join(", ", Core.SurfaceStyles.Ids)}";
        return null;
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // keeps App (and WPF) out of Main's JIT
    static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>A pool thread may still be finishing a log line: a few tries.</summary>
    static void DeleteTemp(string dir)
    {
        for (var i = 0; i < 5 && Directory.Exists(dir); i++)
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { Thread.Sleep(200); }
            catch (UnauthorizedAccessException) { Thread.Sleep(200); }
        }
    }
}
