using System.Diagnostics;
using System.IO;
using QNotch.Modules;

/// <summary>
/// Render-and-exit runs of the real executable (spec/diagnostics.md), each with its own data, temporary folder and instance: the user's
/// imported style and theme collection stay private unless --style custom or --style pack-N asks for them, the drop screen is in its picture,
/// and a refused option leaves nothing behind. Every run with data has Game mode's detection off, so a fullscreen app in front never turns the
/// pictures into the game bar.
/// </summary>
static class DiagnosticsChecks
{
    const string Private = "Brightest allowed style1", Damaged = "The imported theme was not loaded", PackDamaged = "The theme collection was not loaded";
    /// <summary>Names in tests/fixtures/themes/packs/valid/eight.qnotchpack.</summary>
    static readonly string[] PackNames = ["Moon-Glass", "Slate 2", "Deep Blue 5", "Arctic Night 24 Chars xx"];

    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("qnotch-diagnostics-").FullName;
        var children = new List<Child>();
        try
        {
            static string Fixture(string file) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../..", "tests/fixtures/themes", file));
            Child Start(string name, byte[]? custom, byte[]? pack, params string[] args)
            {
                var child = new Child(Path.Combine(root, name), custom, pack, args);
                children.Add(child);
                return child;
            }
            var bytes = File.ReadAllBytes(Fixture("valid/brightest-opaque.qnotchtheme"));
            var eight = File.ReadAllBytes(Fixture("packs/valid/eight.qnotchpack"));
            var broken = "{"u8.ToArray(); // reading it writes a warning to the log, so the log tells whether a run opened the file
            const string Views = "settings-appearance*,tab-home-edit,panel-drop"; // edit mode right before the drop screen: leaving it must not close the panel
            var plain = Start("plain", bytes, eight, "--snapshot", "{out}", "--only", Views, "--data-dir", "{data}");
            var asked = Start("asked", bytes, eight, "--snapshot", "{out}", "--only", Views, "--data-dir", "{data}", "--style", "custom");
            var packed = Start("packed", bytes, eight, "--snapshot", "{out}", "--only", "settings-appearance,tab-home,pill", "--data-dir", "{data}", "--style", "pack-4");
            var beyond = Start("beyond", bytes, File.ReadAllBytes(Fixture("packs/valid/one.qnotchpack")), "--snapshot", "{out}", "--only", "settings-appearance", "--data-dir", "{data}", "--style", "pack-2");
            var frost = Start("frost", bytes, eight, "--snapshot", "{out}", "--only", "settings-appearance,tab-home,pill", "--data-dir", "{data}", "--style", "frost");
            var unread = Start("unread", broken, broken, "--smoke-test", "{out}", "--data-dir", "{data}", "--smoke-probe", "weather"); // boots as a smoke test, then exits
            var read = Start("read", broken, broken, "--snapshot", "{out}", "--only", "settings-appearance", "--data-dir", "{data}", "--style", "custom");
            var readPack = Start("read-pack", broken, broken, "--snapshot", "{out}", "--only", "settings-appearance", "--data-dir", "{data}", "--style", "pack-1");
            var style = Start("style", null, null, "--snapshot", "{out}", "--style", "neon");
            var language = Start("language", null, null, "--snapshot", "{out}", "--language", "xx", "--data-dir", "{data}");

            foreach (var c in new[] { plain, asked, packed, beyond, frost, unread, read, readPack }) Require(c.Exit() == 0, $"{c.Name} failed: {c.Report}");
            Require(!plain.Outlines.Contains(Private) && !plain.Outlines.Contains("#style-custom"), "a snapshot shows the user's imported style without --style custom");
            foreach (var c in new[] { plain, asked, frost })
                Require(!c.Outlines.Contains("#style-pack") && !PackNames.Any(c.Outlines.Contains) && !c.Report.Contains("pack"), $"{c.Name} shows the user's theme collection without --style pack-N");
            Require(plain.Outline("settings-appearance").Contains("#style-default checked"), "a saved style is on in a snapshot");
            Require(asked.Outline("settings-appearance").Split('\n').Any(l => l.Contains(Private) && l.Contains("#style-custom checked")) && asked.Report.Contains("style: custom\n"), "--style custom does not show the imported style");
            var packTiles = packed.Outline("settings-appearance");
            Require(packTiles.Split('\n').Any(l => l.Contains("\"A, custom\"") && l.Contains("#style-pack-4 checked")) && packTiles.Contains("#style-pack-8") && packed.Report.Contains("style: pack-4\n")
                && !packed.Report.Contains("Deep") && !packed.Outlines.Contains(Private) && !packTiles.Contains("#style-custom"), "--style pack-4 does not show the collection, or shows the imported style:\n" + packTiles);
            Require(beyond.Outline("settings-appearance").Contains("#style-default checked") && beyond.Outline("settings-appearance").Contains("#style-pack-1") && !beyond.Outline("settings-appearance").Contains("#style-pack-2"),
                "a place beyond the collection does not show Default");
            Require(frost.Outline("settings-appearance").Contains("#style-frost checked") && frost.Report.Contains("style: frost\n"), "--style frost does not show Frost");
            foreach (var c in new[] { plain, asked })
            {
                Require(File.ReadAllBytes(c.Custom).SequenceEqual(bytes), $"{c.Name} changed the imported style");
                var drop = c.Outline("panel-drop");
                Require(drop.Contains("\"Drop 2 items\"") && drop.Contains("#drop-files-add") && !drop.Contains("#tab-home"), $"{c.Name}: panel-drop is another view:\n{drop}");
            }
            Require(!unread.Log.Contains(Damaged) && !unread.Log.Contains(PackDamaged), "a smoke test opened the user's imported style or collection without being asked");
            Require(read.Log.Contains(Damaged) && !read.Log.Contains(PackDamaged) && !read.Outlines.Contains("#style-custom"), "--style custom does not read the file, shows a damaged one, or opened the collection");
            Require(readPack.Log.Contains(PackDamaged) && !readPack.Log.Contains(Damaged) && !readPack.Outlines.Contains("#style-pack") && readPack.Outline("settings-appearance").Contains("#style-default checked"),
                "--style pack-1 does not read the collection, shows a damaged one, or opened the imported style");
            foreach (var c in new[] { plain, asked, packed, frost })
                Require(File.ReadAllBytes(c.Pack).SequenceEqual(eight), $"{c.Name} changed the collection");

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
        public string Pack => Path.Combine(Data, "collection.qnotchpack");

        public Child(string dir, byte[]? custom, byte[]? pack, string[] args)
        {
            Name = Path.GetFileName(dir);
            (Out, Data, Temp) = (Path.Combine(dir, "out"), Path.Combine(dir, "data"), Path.Combine(dir, "temp"));
            Directory.CreateDirectory(Temp);
            if (custom is not null || pack is not null)
            {
                Directory.CreateDirectory(Data);
                if (custom is not null) File.WriteAllBytes(Custom, custom);
                if (pack is not null) File.WriteAllBytes(Pack, pack);
                File.WriteAllText(Path.Combine(Data, "general.json"), "{ \"Style\": \"custom\" }"); // what is saved never decides
                // A fullscreen app in front turns Game mode on and every picture into the game bar: never in these runs.
                File.WriteAllText(Path.Combine(Data, "gamemode.json"), "{\"AutoDetect\":false}");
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
