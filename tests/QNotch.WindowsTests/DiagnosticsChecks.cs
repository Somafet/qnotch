using System.Diagnostics;
using System.IO;
using QNotch.Modules;

/// <summary>
/// Render-and-exit runs of the real executable (spec/diagnostics.md), each with its own data, temporary folder and instance: the user's
/// imported style stays private unless --style custom asks for it, the drop screen is in its picture, and a refused option leaves nothing behind.
/// </summary>
static class DiagnosticsChecks
{
    const string Private = "Brightest allowed style1", Damaged = "The imported theme was not loaded";

    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("qnotch-diagnostics-").FullName;
        var children = new List<Child>();
        try
        {
            var theme = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "tests/fixtures/themes/valid/brightest-opaque.qnotchtheme"));
            Child Start(string name, byte[]? custom, params string[] args)
            {
                var child = new Child(Path.Combine(root, name), custom, args);
                children.Add(child);
                return child;
            }
            var bytes = File.ReadAllBytes(theme);
            var broken = "{"u8.ToArray(); // reading it writes a warning to the log, so the log tells whether a run opened the file
            const string Views = "settings-appearance*,tab-home-edit,panel-drop"; // edit mode right before the drop screen: leaving it must not close the panel
            var plain = Start("plain", bytes, "--snapshot", "{out}", "--only", Views, "--data-dir", "{data}");
            var asked = Start("asked", bytes, "--snapshot", "{out}", "--only", Views, "--data-dir", "{data}", "--style", "custom");
            var unread = Start("unread", broken, "--smoke-test", "{out}", "--data-dir", "{data}", "--smoke-probe", "weather"); // boots as a smoke test, then exits
            var read = Start("read", broken, "--snapshot", "{out}", "--only", "settings-appearance", "--data-dir", "{data}", "--style", "custom");
            var style = Start("style", null, "--snapshot", "{out}", "--style", "neon");
            var language = Start("language", null, "--snapshot", "{out}", "--language", "xx", "--data-dir", "{data}");

            foreach (var c in new[] { plain, asked, unread, read }) Require(c.Exit() == 0, $"{c.Name} failed: {c.Report}");
            Require(!plain.Outlines.Contains(Private) && !plain.Outlines.Contains("#style-custom"), "a snapshot shows the user's imported style without --style custom");
            Require(plain.Outline("settings-appearance").Contains("#style-default checked"), "a saved style is on in a snapshot");
            Require(asked.Outline("settings-appearance").Split('\n').Any(l => l.Contains(Private) && l.Contains("#style-custom checked")) && asked.Report.Contains("style: custom\n"), "--style custom does not show the imported style");
            foreach (var c in new[] { plain, asked })
            {
                Require(File.ReadAllBytes(c.Custom).SequenceEqual(bytes), $"{c.Name} changed the imported style");
                var drop = c.Outline("panel-drop");
                Require(drop.Contains("\"Drop 2 items\"") && drop.Contains("#drop-files-add") && !drop.Contains("#tab-home"), $"{c.Name}: panel-drop is another view:\n{drop}");
            }
            Require(!unread.Log.Contains(Damaged), "a smoke test opened the user's imported style without --style custom");
            Require(read.Log.Contains(Damaged) && !read.Outlines.Contains("#style-custom"), "--style custom does not read the file, or shows a damaged one");

            foreach (var c in new[] { style, language })
                Require(c.Exit() == 2 && !Directory.Exists(c.Data) && !Directory.Exists(c.Out), $"an unknown {c.Name} is accepted or left a folder");
            foreach (var c in children) Require(Directory.GetFileSystemEntries(c.Temp, "qnotch-*").Length == 0, $"{c.Name} left a temporary data folder");
        }
        finally
        {
            foreach (var c in children) c.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    sealed class Child : IDisposable
    {
        readonly Process _process;
        public string Name { get; }
        public string Out { get; }
        public string Data { get; }
        public string Temp { get; }
        public string Custom => Path.Combine(Data, "custom.qnotchtheme");

        public Child(string dir, byte[]? custom, string[] args)
        {
            Name = Path.GetFileName(dir);
            (Out, Data, Temp) = (Path.Combine(dir, "out"), Path.Combine(dir, "data"), Path.Combine(dir, "temp"));
            Directory.CreateDirectory(Temp);
            if (custom is not null)
            {
                Directory.CreateDirectory(Data);
                File.WriteAllBytes(Custom, custom);
                File.WriteAllText(Path.Combine(Data, "general.json"), "{ \"Style\": \"custom\" }"); // what is saved never decides
            }
            var start = new ProcessStartInfo(Path.Combine(Path.GetDirectoryName(typeof(ModuleList).Assembly.Location)!, "QNotch.exe")) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) start.ArgumentList.Add(a.Replace("{out}", Out).Replace("{data}", Data));
            start.Environment["TEMP"] = start.Environment["TMP"] = Temp;
            start.Environment["QNOTCH_INSTANCE"] = "diagnostics-" + Guid.NewGuid().ToString("N");
            start.Environment["DOTNET_DISABLE_GUI_ERRORS"] = "1";
            start.Environment.Remove("QNOTCH_DATA_DIR");
            _process = Process.Start(start)!;
        }

        public int Exit() => _process.WaitForExit(90_000) ? _process.ExitCode : throw new TimeoutException($"{Name} did not exit");
        public string Report => Read(Path.Combine(Out, "snapshot.txt"));
        public string Outline(string view) => Read(Path.Combine(Out, view + ".txt"));
        public string Outlines => string.Join('\n', Directory.GetFiles(Out, "*.txt").Select(File.ReadAllText));
        public string Log => string.Join('\n', Directory.GetFiles(Path.Combine(Data, "logs")).Select(File.ReadAllText));
        static string Read(string path) => File.Exists(path) ? File.ReadAllText(path) : "";

        public void Dispose()
        {
            if (!_process.HasExited) { _process.Kill(); _process.WaitForExit(); }
            _process.Dispose();
        }
    }
}
