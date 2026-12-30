import Foundation

/// Interface language (spec/localization.md). Code names every text by a stable id; the text is in the catalogs under
/// `locales/` at the repository root: `shared/<code>.json` (text both apps show) and `macos/<code>.json` (Mac text, which
/// wins). The build copies both folders into the app as `Contents/Resources/locales`. A text the active language lacks
/// shows in English, and an id with no English text shows as the id.
///
/// The language is chosen once at startup (`start`), so a change applies on restart. Until `start` runs the language is
/// English, which is what the command line verbs print.
///
/// Give an id only to what a person reads or hears: never to identifiers, saved values, analytics names, log lines or
/// command line output. Write each id as a whole string literal in `L.t`, `L.p`, `L.id` or `L.en`, so
/// `scripts/ui-strings.mjs` finds it.
public enum L {
    public struct Language: Equatable {
        public let code: String
        /// The language's own name ("Italiano"), whatever the interface language is.
        public let name: String
    }

    /// What a run starts with: the saved choice, the language it resolves to, and whether someone picked it.
    public struct Choice: Equatable {
        /// The active language code.
        public let code: String
        /// The saved choice this run started with: "" for System default, else a code.
        public let startChoice: String
        /// The language the user picked (or a diagnostics run forces); nil with System default.
        public let explicit: String?
    }

    /// One language's texts: the shared catalog with the Mac one over it. An empty text counts as missing.
    struct Table {
        let code: String
        let strings: [String: String]

        static func load(_ code: String, from directory: URL?) -> Table {
            var strings: [String: String] = [:]
            strings.reserveCapacity(2048)
            for layer in ["shared", "macos"] {
                guard let entries = L.read(layer, code, from: directory)?["strings"] as? [String: Any] else { continue }
                for (id, value) in entries { if let text = value as? String, !text.isEmpty { strings[id] = text } }
            }
            return Table(code: code, strings: strings)
        }

        /// The member of the family `id` for `count`: its category in this language, else its `other`.
        func member(_ id: String, _ count: Int) -> String? {
            strings[id + "." + L.category(code, count)] ?? strings[id + ".other"]
        }
    }

    private final class State {
        let directory: URL?
        let choice: Choice
        let english: Table
        let active: Table
        let dateLocale: Locale

        init(directory: URL?, choice: Choice) {
            self.directory = directory
            self.choice = choice
            english = Table.load("en", from: directory)
            active = choice.code == "en" ? english : Table.load(choice.code, from: directory)
            dateLocale = L.dateLocale(for: choice.code, system: Locale.current)
        }
    }

    /// English from the default folder until `start` replaces it, built on first use. `start` sets it
    /// directly, so a normal launch never loads the English default only to replace it.
    private static var started: State?
    private static let lock = NSLock()
    private static var state: State {
        lock.lock(); defer { lock.unlock() }
        if let started { return started }
        let english = State(directory: defaultDirectory(), choice: Choice(code: "en", startChoice: "", explicit: nil))
        started = english
        return english
    }

    // MARK: Text

    /// The text of `id` in the active language, else in English, else the id itself; `{0}`, `{1}`… are filled from `args`.
    /// Format numbers and dates first and pass the result.
    public static func t(_ id: String, _ args: CustomStringConvertible...) -> String {
        let state = state
        return fill(state.active.strings[id] ?? state.english.strings[id] ?? id, args)
    }

    /// A counted text: the member of the family `id` (`id.one`, `id.other`) for `count`, which is `{0}`; `args` follow
    /// from `{1}`. A member the active language lacks uses its `other`; a family it lacks is looked up in English.
    public static func p(_ id: String, _ count: Int, _ args: CustomStringConvertible...) -> String {
        let state = state
        return fill(state.active.member(id, count) ?? state.english.member(id, count) ?? id, [count as CustomStringConvertible] + args)
    }

    /// Marks an id without looking it up: for a table whose entries are shown later with `L.t(entry)`.
    public static func id(_ id: String) -> String { id }

    /// The English text, whatever the active language: for command line output, consumer JSON and logs.
    public static func en(_ id: String, _ args: CustomStringConvertible...) -> String {
        fill(state.english.strings[id] ?? id, args)
    }

    // MARK: The language

    /// The active language code ("en" until `start` runs).
    public static var code: String { state.choice.code }
    /// The saved choice this run started with: "" for System default, else a code. Settings compares the saved choice with it.
    public static var startChoice: String { state.choice.startChoice }
    /// The language the user picked (or a diagnostics run forces), or nil with System default. The Calculator's System
    /// language follows it.
    public static var explicit: String? { state.choice.explicit }
    /// For day and month names in the active language. Number formats do not follow the interface language.
    public static var dateLocale: Locale { state.dateLocale }

    /// The languages Settings offers: every language with a shared catalog, English first and the rest by code.
    public static var languages: [Language] { languages(in: state.directory) }

    /// The code as the catalogs spell it, or nil when no shared catalog has it.
    public static func known(_ code: String?) -> String? { known(code, codes: languages.map(\.code)) }

    /// Selects the language before any text is built. A missing or unknown saved choice counts as System default.
    /// A diagnostics run passes `forced`, which wins over the saved choice and the system.
    public static func start(saved: String?, forced: String? = nil, preferred: [String] = Locale.preferredLanguages, directory: URL? = nil) {
        let directory = directory ?? defaultDirectory()
        let choice = resolve(saved: saved, forced: forced, preferred: preferred, codes: codes(in: directory))
        let next = State(directory: directory, choice: choice)
        lock.lock(); started = next; lock.unlock()
    }

    /// The rule behind `start`. System default takes the first supported language of `preferred`, in order; a regional
    /// form matches its base language (`it-IT` is `it`). With no match the interface is English.
    public static func resolve(saved: String?, forced: String?, preferred: [String], codes: [String]) -> Choice {
        let startChoice = known(saved, codes: codes) ?? ""
        let explicit = known(forced, codes: codes) ?? (startChoice.isEmpty ? nil : startChoice)
        return Choice(code: explicit ?? fromSystem(preferred, codes: codes), startChoice: startChoice, explicit: explicit)
    }

    static func fromSystem(_ preferred: [String], codes: [String]) -> String {
        for identifier in preferred {
            var parts = identifier.replacingOccurrences(of: "_", with: "-").split(separator: "-").map(String.init)
            while !parts.isEmpty {
                let tag = parts.joined(separator: "-")
                if let match = known(tag, codes: codes) { return match }
                // Some preferred languages specify the region without the Chinese script.
                if ["zh-cn", "zh-sg"].contains(tag.lowercased()), let match = known("zh-Hans", codes: codes) { return match }
                parts.removeLast()
            }
        }
        return "en"
    }

    static func known(_ code: String?, codes: [String]) -> String? {
        guard let code, !code.isEmpty else { return nil }
        return codes.first { $0.caseInsensitiveCompare(code) == .orderedSame }
    }

    /// Simplified Chinese uses the same form for all counts, including 1.
    static func category(_ code: String, _ count: Int) -> String { code != "zh-Hans" && count == 1 ? "one" : "other" }

    /// The system locale when it already speaks the interface language, so the user's own date preferences stay.
    /// Otherwise the interface language with the system's region, which keeps the region's order and clock.
    static func dateLocale(for code: String, system: Locale) -> Locale {
        let systemLanguage = system.identifier.replacingOccurrences(of: "_", with: "-").split(separator: "-").first.map(String.init) ?? ""
        let base = code.split(separator: "-").first.map(String.init) ?? code
        if systemLanguage.caseInsensitiveCompare(base) == .orderedSame,
           code != "zh-Hans" || system.language.script?.identifier == "Hans" { return system }
        var components = Locale.Components(identifier: code)
        components.region = system.region
        return Locale(components: components)
    }

    // MARK: Catalogs

    /// `{0}` becomes the first value and so on. A placeholder with no value stays as written.
    static func fill(_ text: String, _ args: [CustomStringConvertible]) -> String {
        guard !args.isEmpty, text.contains("{") else { return text }
        var result = "", rest = Substring(text)
        while let open = rest.firstIndex(of: "{") {
            result += rest[..<open]
            let tail = rest[rest.index(after: open)...]
            if let close = tail.firstIndex(of: "}"), let index = Int(tail[..<close]), index >= 0, index < args.count, tail[..<close].allSatisfy(\.isASCII) {
                result += args[index].description
                rest = tail[tail.index(after: close)...]
            } else {
                result += "{"
                rest = tail
            }
        }
        return result + rest
    }

    static func languages(in directory: URL?) -> [Language] {
        codes(in: directory).map { code in
            // Only the catalog's name is read, not its texts.
            let name = (directory?.appendingPathComponent("shared").appendingPathComponent(code + ".json"))
                .flatMap { try? Data(contentsOf: $0) }
                .flatMap { JSONScan.topLevelValue("name", in: $0) }
                .flatMap { try? JSONSerialization.jsonObject(with: $0, options: .fragmentsAllowed) as? String }
            return Language(code: code, name: name?.isEmpty == false ? name! : code)
        }
    }

    /// The codes with a shared catalog, English first and the rest by code.
    static func codes(in directory: URL?) -> [String] {
        guard let directory, let files = try? FileManager.default.contentsOfDirectory(atPath: directory.appendingPathComponent("shared").path) else { return [] }
        let codes = files.filter { $0.hasSuffix(".json") }.map { String($0.dropLast(5)) }
        return codes.sorted { ($0 == "en" ? 0 : 1, $0) < ($1 == "en" ? 0 : 1, $1) }
    }

    private static func read(_ layer: String, _ code: String, from directory: URL?) -> [String: Any]? {
        guard let file = directory?.appendingPathComponent(layer).appendingPathComponent(code + ".json"),
              let data = try? Data(contentsOf: file) else { return nil }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
    }

    /// The app's `Contents/Resources/locales`. A development binary or a test run has no bundle around it, so it uses
    /// the repository's own `locales/`, found above the binary.
    static func defaultDirectory() -> URL? {
        directory(resources: Bundle.main.resourceURL, executable: Bundle.main.executableURL, code: Bundle(for: State.self).bundleURL) {
            FileManager.default.fileExists(atPath: $0.appendingPathComponent("shared/en.json").path)
        }
    }

    /// The rule behind `defaultDirectory`. An executable inside an app bundle (`X.app/Contents/MacOS/…`) reads that
    /// bundle's resources or nothing: an incomplete app never picks up a `locales` folder beside or above it.
    /// Only a binary outside a bundle walks up from itself and from `code`, the bundle its code is in (the test bundle).
    /// `name` is the folder to find: the built-in themes (`NotchTheme`) are found the same way.
    static func directory(named name: String = "locales", resources: URL?, executable: URL?, code: URL?, hasEnglish: (URL) -> Bool) -> URL? {
        if let bundled = resources?.appendingPathComponent(name, isDirectory: true), hasEnglish(bundled) { return bundled }
        if let executable, isInsideApp(executable) { return nil }
        for start in [executable, code].compactMap({ $0 }) {
            var folder = start.resolvingSymlinksInPath()
            for _ in 0..<10 {
                folder.deleteLastPathComponent()
                let candidate = folder.appendingPathComponent(name, isDirectory: true)
                if hasEnglish(candidate) { return candidate }
                if folder.path == "/" { break }
            }
        }
        return nil
    }

    static func isInsideApp(_ executable: URL) -> Bool {
        let parts = executable.resolvingSymlinksInPath().pathComponents
        guard parts.count >= 4 else { return false }
        return parts[parts.count - 2] == "MacOS" && parts[parts.count - 3] == "Contents" && parts[parts.count - 4].hasSuffix(".app")
    }
}
