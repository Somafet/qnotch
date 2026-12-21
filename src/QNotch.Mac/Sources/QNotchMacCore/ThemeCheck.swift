import Foundation

/// The first problem with a theme file or a collection, for authors (spec/picture-themes.md, Making one): `OK`, or the error's
/// code and, for a collection, its place (`fields at themes[0].parts[0].x`). The app itself never says what is wrong; this runs
/// from the tests, as on Windows (docs/macos/README.md).
enum ThemeCheck {
    static func check(_ url: URL) -> String {
        if url.pathExtension.lowercased() == ThemeCollection.fileExtension {
            let data: Data
            do { data = try NotchTheme.read(url, maximum: ThemeCollection.maximumBytes) } catch { return code(error) }
            guard let problem = ThemeCollection.problem(in: data) else { return "OK" }
            return problem.error.code + (problem.at.map { " at " + $0 } ?? "")
        }
        do { _ = try NotchTheme(contentsOf: url); return "OK" } catch { return code(error) }
    }

    private static func code(_ error: Error) -> String { (error as? ThemeError)?.code ?? ThemeError.read.code }
}
