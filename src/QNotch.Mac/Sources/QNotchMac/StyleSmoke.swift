import AppKit
import QNotchMacCore

/// `style` (spec/themes.md, Checks): the tiles in Settings recolor the real notch, its panel and the satellites, with a
/// camera housing and without one, and Default brings the old look back. Runs start with Default and end with it.
enum StyleSmoke {
    static func check(_ run: SnapshotRun) throws {
        let shell = run.shell
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("style", message) }
        }
        func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }
        func find(_ id: String, in view: NSView?) throws -> NSView {
            guard let found = views(in: view).first(where: { $0.identifier?.rawValue == id }) else { throw NativeSmokeTest.Failure("style", "Missing \(id)") }
            return found
        }
        let original = shell.general
        let standard = [Palette.surface, Palette.card, Palette.stroke, Palette.strokeStrong, Palette.accent]
        try require(shell.style == NotchTheme.defaultStyle && shell.surface.gradient == nil, "The run did not start with Default")
        defer {
            shell.close(restoreFocus: false)
            shell.updateGeneral { $0 = original }
        }
        shell.close(restoreFocus: false)
        shell.endPeek()
        if NSScreen.screens.count > 1 { shell.updateGeneral { $0.allDisplays = true } }
        let settings = shell.makeSettings()
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        try require(shell.customTheme == nil && !views(in: page).contains { $0.identifier?.rawValue == "style-custom" }, "The run shows the imported style")

        func choose(_ style: String) throws {
            guard let tile = try find("style-" + style, in: page) as? StyleTile else { throw NativeSmokeTest.Failure("style", "style-\(style) is not a tile") }
            tile.performClick(nil)
            try require(shell.style == style && tile.isChosen, "The tile \(style) did not select its style")
            try require(shell.general.accent == original.accent, "Choosing \(style) changed the Accent color")
        }
        for style in NotchTheme.builtInStyles {
            try choose(style)
            guard let theme = shell.theme(style) else { throw NativeSmokeTest.Failure("style", "\(style) is not bundled") }
            let surfaces = [shell.surface] + shell.satellites.values.map(\.surface)
            let fill = [theme.top, theme.bottom].map { Palette.color($0, alpha: CGFloat(opacity(theme)) / 100).cgColor }
            try require(surfaces.allSatisfy { $0.gradient?.fill.colors as? [CGColor] == fill }, "\(style) is not on every notch")
            for (name, layout) in [("housing", SnapshotViews.notchedDisplay), ("virtual", SnapshotViews.virtualDisplay)] {
                try shell.withDiagnosticLayout(layout) {
                    defer { Motion.fromKeyboard { shell.close(restoreFocus: false) } }
                    try checkPixels(theme, shell.surface, "\(style), \(name), collapsed")
                    Motion.fromKeyboard { shell.open(keyboard: false, recordAction: false); shell.selectTab("home") }
                    let content = shell.panel.contentView
                    run.notch("style-\(style)-\(name)")
                    try require(views(in: content).contains { ($0 as? FillView)?.fill == Palette.color(theme.card) }, "\(style): no card in its color")
                    try require((find("tab-home", in: content) as? NSButton)?.contentTintColor == Palette.color(theme.accent), "\(style): the selected tab is not in its accent")
                    try checkPixels(theme, shell.surface, "\(style), \(name), open")
                }
            }
        }
        try choose(NotchTheme.defaultStyle)
        try require(([shell.surface] + shell.satellites.values.map(\.surface)).allSatisfy { $0.gradient == nil }, "Default left a gradient on a notch")
        try require([Palette.surface, Palette.card, Palette.stroke, Palette.strokeStrong, Palette.accent] == standard, "Default did not bring the colors back")
        run.log("style", ["satellites=\(shell.satellites.count)"])
        run.pass("style")
    }

    private static func opacity(_ theme: NotchTheme) -> Int {
        NSWorkspace.shared.accessibilityDisplayShouldReduceTransparency ? 100 : theme.opacity
    }

    /// The drawn background 3 points inside the shape's leading side, where no content is: black beside a camera housing, the
    /// gradient elsewhere.
    private static func checkPixels(_ theme: NotchTheme, _ surface: NotchSurfaceView, _ phase: String) throws {
        guard let gradient = surface.gradient, let window = surface.window, gradient.housing.isHidden == !surface.housing else { throw NativeSmokeTest.Failure("style", "\(phase): no gradient, or not the camera housing's black") }
        // A view's picture may leave a masked layer out. Every point read here is inside the shape, so the mask changes nothing.
        let mask = gradient.layer.mask
        gradient.layer.mask = nil
        defer { gradient.layer.mask = mask }
        let image = NSBitmapImageRep(cgImage: try ShellController.image(of: surface))
        let shape = surface.shapeRect.offsetBy(dx: -window.frame.minX, dy: -window.frame.minY)
        let x = Int((shape.minX + (surface.integrated ? DisplayLayout.flare : 0) + 3) * 2)
        func require(_ depth: CGFloat, _ expected: NotchTheme.Color, opacity: Int) throws {
            let found = image.colorAt(x: x, y: Int((surface.bounds.height - shape.maxY + depth) * 2))
            let values = found.map { [$0.redComponent * 255, $0.greenComponent * 255, $0.blueComponent * 255, $0.alphaComponent * 100] } ?? []
            let wanted = [expected.red, expected.green, expected.blue, opacity]
            guard values.count == 4, zip(values, wanted).allSatisfy({ abs($0 - CGFloat($1)) <= 6 }) else {
                let text = values.map { String(Int($0.rounded())) }.joined(separator: " ")
                throw NativeSmokeTest.Failure("style", "\(phase): \(text) at \(Int(depth)) of \(Int(shape.height)) points, expected \(wanted)")
            }
        }
        var top: CGFloat = 0
        if surface.housing {
            try require(surface.band / 2, NotchTheme.Color(red: 0, green: 0, blue: 0), opacity: 100)
            top = surface.band + SurfaceGradient.housingFade
        }
        // A collapsed notch beside a camera housing is all black.
        guard shape.height > top + 60 || top == 0 else { return }
        for depth in [top + (shape.height - top) * 0.35, top + (shape.height - top) * 0.65] {
            try require(depth, theme.top.mix(theme.bottom, Double((depth - top) / (shape.height - top))), opacity: opacity(theme))
        }
    }
}
