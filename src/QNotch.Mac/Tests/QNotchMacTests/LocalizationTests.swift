import XCTest
@testable import QNotchMacCore
@testable import QNotchMac

/// The interface language runtime and its setting (spec/localization.md).
final class LocalizationTests: XCTestCase {
    private var folder: URL!

    override func setUpWithError() throws {
        folder = FileManager.default.temporaryDirectory.appendingPathComponent("qnotch-locales-\(UUID().uuidString)", isDirectory: true)
        try write("shared", "en", name: "English", [
            "t.everywhere": "shared en", "t.shared-only": "shared en", "t.platform-en": "shared en", "t.english-only": "English only",
            "t.empty": "English for empty", "t.swap": "{0} to {1}", "t.same": "{0} and {0}", "t.short": "{0}, {1}, {2}",
            "files.count.one": "{0} file", "files.count.other": "{0} files",
            "sent.count.one": "Sent 1 file to {1}", "sent.count.other": "Sent {0} files to {1}",
            "only.english.one": "one thing", "only.english.other": "{0} things", "plain.other": "{0} lines"
        ])
        try write("shared", "it", name: "Italiano", [
            "t.everywhere": "shared it", "t.shared-only": "shared it", "t.empty": "", "t.swap": "da {1} a {0}",
            "files.count.other": "{0} file", "sent.count.one": "1 file inviato a {1}", "sent.count.other": "{0} file inviati a {1}",
            "plain.one": "una riga", "plain.other": "{0} righe"
        ])
        try write("shared", "de", name: "Deutsch", [:])
        try write("macos", "en", name: nil, ["t.everywhere": "mac en", "t.platform-en": "mac en"])
        try write("macos", "it", name: nil, ["t.everywhere": "mac it"])
    }

    override func tearDown() {
        // Every other test reads English from the repository's catalogs.
        L.start(saved: nil, forced: "en")
        try? FileManager.default.removeItem(at: folder)
    }

    private func write(_ layer: String, _ code: String, name: String?, _ strings: [String: String]) throws {
        let directory = folder.appendingPathComponent(layer, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        var catalog: [String: Any] = ["code": code, "strings": strings]
        if let name { catalog["name"] = name }
        try JSONSerialization.data(withJSONObject: catalog).write(to: directory.appendingPathComponent(code + ".json"))
    }

    private func start(_ saved: String?, forced: String? = nil, preferred: [String] = ["en-US"]) {
        L.start(saved: saved, forced: forced, preferred: preferred, directory: folder)
    }

    func testLookupOrderIsPlatformThenSharedThenEnglishThenTheId() {
        start("it")
        XCTAssertEqual(L.code, "it")
        XCTAssertEqual(L.t("t.everywhere"), "mac it")
        XCTAssertEqual(L.t("t.shared-only"), "shared it")
        XCTAssertEqual(L.t("t.platform-en"), "mac en", "English: the platform file wins over the shared one")
        XCTAssertEqual(L.t("t.english-only"), "English only")
        XCTAssertEqual(L.t("t.nowhere"), "t.nowhere")
        start("en")
        XCTAssertEqual(L.t("t.everywhere"), "mac en")
        XCTAssertEqual(L.t("t.shared-only"), "shared en")
    }

    func testEmptyTextCountsAsMissing() {
        start("it")
        XCTAssertEqual(L.t("t.empty"), "English for empty")
    }

    func testPlaceholdersFillInAnyOrderAndCarryNoFormat() {
        start("en")
        XCTAssertEqual(L.t("t.swap", "A", "B"), "A to B")
        XCTAssertEqual(L.t("t.same", 1234567), "1234567 and 1234567")
        XCTAssertEqual(L.t("t.short", "a"), "a, {1}, {2}", "A placeholder with no value stays")
        XCTAssertEqual(L.fill("{x} {} {0", ["a"]), "{x} {} {0")
        XCTAssertEqual(L.fill("{0}{1}", ["{1}", "b"]), "{1}b", "A value is never read as a placeholder")
        start("it")
        XCTAssertEqual(L.t("t.swap", "A", "B"), "da B a A")
    }

    func testPluralsUseTheCategoryThenOtherThenEnglish() {
        start("en")
        XCTAssertEqual(L.p("files.count", 1), "1 file")
        XCTAssertEqual(L.p("files.count", 0), "0 files")
        XCTAssertEqual(L.p("files.count", 2), "2 files")
        XCTAssertEqual(L.p("sent.count", 1, "pixel"), "Sent 1 file to pixel")
        XCTAssertEqual(L.p("sent.count", 3, "pixel"), "Sent 3 files to pixel")
        XCTAssertEqual(L.p("plain", 1), "1 lines", "English without a `one` uses `other`")
        XCTAssertEqual(L.p("no.family", 2), "no.family")
        start("it")
        XCTAssertEqual(L.p("files.count", 1), "1 file", "A member the language lacks uses its own `other`")
        XCTAssertEqual(L.p("sent.count", 1, "pixel"), "1 file inviato a pixel")
        XCTAssertEqual(L.p("sent.count", 5, "pixel"), "5 file inviati a pixel")
        XCTAssertEqual(L.p("plain", 1), "una riga", "A language may have a `one` English lacks")
        XCTAssertEqual(L.p("only.english", 1), "one thing", "A family the language lacks is English, with English's category")
        XCTAssertEqual(L.p("only.english", 4), "4 things")
    }

    func testEnglishFormAndIdMarker() {
        start("it")
        XCTAssertEqual(L.en("t.everywhere"), "mac en")
        XCTAssertEqual(L.en("t.swap", "A", "B"), "A to B")
        XCTAssertEqual(L.en("t.nowhere"), "t.nowhere")
        XCTAssertEqual(L.t(L.id("t.shared-only")), "shared it")
    }

    func testSystemDefaultTakesTheFirstSupportedPreferredLanguage() {
        let codes = ["en", "it", "zh-Hans"]
        func code(_ preferred: [String]) -> String { L.resolve(saved: "", forced: nil, preferred: preferred, codes: codes).code }
        XCTAssertEqual(code(["it-IT"]), "it")
        XCTAssertEqual(code(["it_IT"]), "it")
        XCTAssertEqual(code(["fr-FR", "it-CH", "en-US"]), "it")
        XCTAssertEqual(code(["en-GB", "it-IT"]), "en")
        XCTAssertEqual(code(["zh-Hans-CN"]), "zh-Hans")
        XCTAssertEqual(code(["zh_CN", "en-US"]), "zh-Hans")
        XCTAssertEqual(code(["fr-FR", "zh-sg"]), "zh-Hans")
        XCTAssertEqual(code(["zh-Hant-CN", "zh-TW", "zh-HK", "zh-MO", "it-IT"]), "it")
        XCTAssertEqual(code(["fr-FR", "de-DE"]), "en")
        XCTAssertEqual(code([]), "en")
    }

    func testSimplifiedChineseCatalog() throws {
        let directory = try XCTUnwrap(L.defaultDirectory())
        L.start(saved: "zh-hans", preferred: ["en-US"], directory: directory)
        XCTAssertEqual(L.explicit, "zh-Hans")
        XCTAssertTrue(L.languages.contains(L.Language(code: "zh-Hans", name: "简体中文")))
        XCTAssertEqual(L.t("settings.general.language"), "语言")
        XCTAssertEqual(L.t("tour.drag-files-onto-the-notch"), "将文件拖到刘海上。")
        XCTAssertEqual(L.t("filetray.drop-files-on-the-notch"), "将文件拖到刘海上")
        for count in [0, 1, 2] {
            XCTAssertEqual(L.category("zh-Hans", count), "other")
            XCTAssertEqual(L.p("filetray.copied-files-to", count, "Demo"), "已将 \(count) 个文件复制到 Demo")
        }
        let locale = L.dateLocale(for: "zh-Hans", system: Locale(identifier: "zh-Hant-TW"))
        XCTAssertEqual(locale.language.script?.identifier, "Hans")
        XCTAssertEqual(locale.region?.identifier, "TW")
    }

    func testSavedChoiceForcedLanguageAndUnknownCodes() {
        let codes = ["en", "it"]
        XCTAssertEqual(L.resolve(saved: "", forced: nil, preferred: ["it-IT"], codes: codes), L.Choice(code: "it", startChoice: "", explicit: nil))
        XCTAssertEqual(L.resolve(saved: nil, forced: nil, preferred: ["it-IT"], codes: codes), L.Choice(code: "it", startChoice: "", explicit: nil))
        XCTAssertEqual(L.resolve(saved: "en", forced: nil, preferred: ["it-IT"], codes: codes), L.Choice(code: "en", startChoice: "en", explicit: "en"))
        XCTAssertEqual(L.resolve(saved: "IT", forced: nil, preferred: ["en-US"], codes: codes), L.Choice(code: "it", startChoice: "it", explicit: "it"))
        XCTAssertEqual(L.resolve(saved: "xx", forced: nil, preferred: ["it-IT"], codes: codes), L.Choice(code: "it", startChoice: "", explicit: nil),
                       "An unknown code counts as System default")
        XCTAssertEqual(L.resolve(saved: "it", forced: "en", preferred: ["it-IT"], codes: codes), L.Choice(code: "en", startChoice: "it", explicit: "en"),
                       "A diagnostics run wins over the saved choice and the system")
    }

    func testStartKeepsTheStartingChoiceForSettings() {
        start("", preferred: ["it-IT"])
        XCTAssertEqual(L.code, "it")
        XCTAssertEqual(L.startChoice, "")
        XCTAssertNil(L.explicit)
        start("it")
        XCTAssertEqual(L.startChoice, "it")
        XCTAssertEqual(L.explicit, "it")
        XCTAssertEqual(L.known("IT"), "it")
        XCTAssertNil(L.known("xx"))
        XCTAssertNil(L.known(""))
    }

    func testLanguagesAreEnglishFirstThenByCodeWithTheirOwnNames() {
        start("it")
        XCTAssertEqual(L.languages, [L.Language(code: "en", name: "English"), L.Language(code: "de", name: "Deutsch"), L.Language(code: "it", name: "Italiano")])
    }

    func testDateLocaleSpeaksTheInterfaceLanguageAndKeepsTheRegion() {
        let american = Locale(identifier: "en_US")
        XCTAssertEqual(L.dateLocale(for: "en", system: american), american, "The system locale stays when it already speaks the language")
        let italian = L.dateLocale(for: "it", system: american)
        XCTAssertEqual(italian.language.languageCode?.identifier, "it")
        XCTAssertEqual(italian.region?.identifier, "US")
        let formatter = DateFormatter()
        formatter.locale = italian
        formatter.timeZone = TimeZone(identifier: "UTC")
        formatter.setLocalizedDateFormatFromTemplate("EEEEMMMM")
        let monday = formatter.string(from: Date(timeIntervalSince1970: 1_764_000_000)).lowercased()
        XCTAssertTrue(monday.contains("novembre") && monday.contains("lunedì"), monday)
    }

    func testTheRepositoryCatalogsLoadWithoutABundle() throws {
        let directory = try XCTUnwrap(L.defaultDirectory(), "locales/ was not found above the test binary")
        L.start(saved: "it", directory: directory)
        XCTAssertEqual(L.t("settings.general.language"), "Lingua")
        XCTAssertEqual(L.en("settings.general.language"), "Language")
        XCTAssertEqual(L.t("settings.general.language.restart"), "Riavvia ora")
        XCTAssertEqual(L.languages.first, L.Language(code: "en", name: "English"))
        XCTAssertTrue(L.languages.contains(L.Language(code: "it", name: "Italiano")))
        L.start(saved: nil, forced: "en", directory: directory)
        XCTAssertEqual(L.t("settings.general.language.restart"), "Restart Now", "macOS overrides the shared English button capitalization")
    }

    func testOnlyABinaryOutsideAnAppBundleLooksAboveItselfForCatalogs() {
        let above = URL(fileURLWithPath: "/work/repo/locales")
        let exists: (URL) -> Bool = { $0.path == above.path || $0.path == "/Apps/Good.app/Contents/Resources/locales" }
        let development = URL(fileURLWithPath: "/work/repo/src/QNotch.Mac/.build/release/QNotch")
        XCTAssertEqual(L.directory(resources: development.deletingLastPathComponent(), executable: development, code: nil, hasEnglish: exists)?.path, above.path)
        let tests = URL(fileURLWithPath: "/work/repo/src/QNotch.Mac/.build/release/Tests.xctest")
        XCTAssertEqual(L.directory(resources: nil, executable: URL(fileURLWithPath: "/Developer/usr/bin/xctest"), code: tests, hasEnglish: exists)?.path, above.path)

        let good = URL(fileURLWithPath: "/Apps/Good.app/Contents/MacOS/QNotch")
        XCTAssertEqual(L.directory(resources: URL(fileURLWithPath: "/Apps/Good.app/Contents/Resources"), executable: good, code: nil, hasEnglish: exists)?.path,
                       "/Apps/Good.app/Contents/Resources/locales")
        // An app without its catalogs reads nothing, even with a locales folder above it.
        let incomplete = URL(fileURLWithPath: "/work/repo/dist/QNotch.app/Contents/MacOS/QNotch")
        XCTAssertNil(L.directory(resources: URL(fileURLWithPath: "/work/repo/dist/QNotch.app/Contents/Resources"), executable: incomplete,
                                 code: URL(fileURLWithPath: "/work/repo/dist/QNotch.app"), hasEnglish: exists))
        XCTAssertTrue(L.isInsideApp(incomplete))
        XCTAssertFalse(L.isInsideApp(development))
        XCTAssertFalse(L.isInsideApp(URL(fileURLWithPath: "/Applications/Xcode.app/Contents/Developer/usr/bin/xctest")))
    }

    // MARK: Storage

    private func decode(_ json: String) throws -> GeneralSettings {
        try JSONDecoder().decode(GeneralSettings.self, from: Data(json.utf8))
    }

    func testLanguageIsSavedAsTextAndMissingOrOddValuesAreSystemDefault() throws {
        XCTAssertEqual(GeneralSettings().language, "")
        XCTAssertEqual(try decode(#"{"pinned":true}"#).language, "")
        XCTAssertEqual(try decode(#"{"language":"it","pinned":true}"#).language, "it")
        let odd = try decode(#"{"language":5,"pinned":true,"hoverDelayMs":200}"#)
        XCTAssertEqual(odd.language, "")
        XCTAssertTrue(odd.pinned, "The rest of the file loads as before")
        XCTAssertEqual(odd.hoverDelayMs, 200)
        // An unknown code is kept as saved and resolved as System default at startup.
        let unknown = try decode(#"{"language":"xx"}"#)
        XCTAssertEqual(L.resolve(saved: unknown.language, forced: nil, preferred: ["en-US"], codes: ["en", "it"]).startChoice, "")

        var settings = GeneralSettings()
        let systemDefault = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(settings)) as? [String: Any])
        XCTAssertEqual(systemDefault["language"] as? String, "")
        settings.language = "it"
        let saved = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(settings)) as? [String: Any])
        XCTAssertEqual(saved["language"] as? String, "it")
        XCTAssertEqual(try JSONDecoder().decode(GeneralSettings.self, from: JSONEncoder().encode(settings)), settings)
    }

    func testLanguageSurvivesTheSettingsStore() throws {
        let store = SettingsStore(directory: folder.appendingPathComponent("data", isDirectory: true))
        var settings = GeneralSettings()
        settings.language = "it"
        XCTAssertTrue(store.save("general", settings))
        XCTAssertEqual(store.load("general", default: GeneralSettings()).language, "it")
        let text = try String(contentsOf: folder.appendingPathComponent("data/general.json"), encoding: .utf8)
        XCTAssertTrue(text.contains("\"language\""))
    }

    func testLanguageIsNotInSetupCodes() {
        func code(_ language: String) -> String {
            var general = GeneralSettings()
            general.language = language
            return SetupCode.export(SetupCode.Snapshot(general: general, gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                                                       notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings()))
        }
        XCTAssertEqual(code("it"), code(""))
    }

    func testApplyingASetupCodeKeepsWhatChangedSinceCheck() throws {
        func snapshot(_ change: (inout GeneralSettings) -> Void) -> SetupCode.Snapshot {
            var general = GeneralSettings()
            change(&general)
            return SetupCode.Snapshot(general: general, gameMode: GameModeSettings(), timer: TimerSettings(), weather: WeatherSettings(),
                                      notifications: NotificationSettings(), ai: AiSettings(), agents: AgentsSettings())
        }
        let code = SetupCode.export(snapshot { $0.hoverDelayMs = 300 })
        // Check, with English saved.
        let checked = try SetupCode.read(code, current: snapshot { $0.language = "en" }, modules: [])
        XCTAssertEqual(checked.result.general.language, "en")
        // Then Italiano and the pin are chosen, and Apply is pressed.
        let now = snapshot { $0.language = "it"; $0.pinned = true }
        let applied = try XCTUnwrap(SettingsController.setupToApply(code, current: now, modules: []))
        XCTAssertEqual(applied.general.language, "it", "A code carries no language, so the saved one stays")
        XCTAssertTrue(applied.general.pinned)
        XCTAssertEqual(applied.general.hoverDelayMs, 300, "What the code carries is applied")
        XCTAssertNil(SettingsController.setupToApply("not a code", current: now, modules: []))
    }
}
