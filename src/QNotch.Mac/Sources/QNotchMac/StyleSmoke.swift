import AppKit
import QNotchMacCore

/// `style` (spec/themes.md, Checks): the tiles in Settings recolor the real notch, its panel and the satellites, with a
/// camera housing and without one, and Default brings the old look back. A glass style (Frost) also has its reflection and
/// lower bevel, collapsed and open, and on the open panel its rim with catchlights, glow, pointer light, inset cards, glass
/// text and accent, none of them in a camera housing's strip, and its fallbacks for reduced motion, reduced transparency and
/// increased contrast. The tint is checked alone, then each light over it, in pictures drawn with the masked layers that a
/// view's own picture leaves out; those pictures are written as `style-<id>-<display>-glass` (open) and
/// `-collapsed-glass`. Runs start with Default and end with it.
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
        let glassStyles = NotchTheme.builtInStyles.filter { NotchTheme.builtIn[$0]?.glass != nil }
        try require(glassStyles == ["frost"], "Frost is not the only bundled glass style: \(glassStyles)")
        let standard = [Palette.surface, Palette.card, Palette.stroke, Palette.strokeStrong, Palette.accent]
        try require(shell.style == NotchTheme.defaultStyle && shell.surface.gradient == nil, "The run did not start with Default")
        // The same checks whatever this Mac's display options are; checkGlass turns each fallback on in turn.
        DisplayOptions.reduceTransparencyOverride = false
        DisplayOptions.increaseContrastOverride = false
        defer {
            shell.close(restoreFocus: false)
            DisplayOptions.reduceTransparencyOverride = nil
            DisplayOptions.increaseContrastOverride = nil
            shell.updateGeneral { $0 = original }
            shell.displayOptionsChanged()
        }
        shell.close(restoreFocus: false)
        shell.endPeek()
        if NSScreen.screens.count > 1 { shell.updateGeneral { $0.allDisplays = true } }
        let settings = shell.makeSettings()
        settings.select("appearance", animated: false)
        let page = settings.window.contentView
        try require(shell.customTheme == nil && !views(in: page).contains { $0.identifier?.rawValue == "style-custom" }, "The run shows the imported style")
        try require(shell.collection == nil && !views(in: page).contains { $0.identifier?.rawValue.hasPrefix("style-pack-") == true }, "The run shows the installed collection")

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
                    try require(shell.surface.edges?.glass == theme.glass && shell.surface.lightsPointer == false, "\(style), \(name): glass edges on a collapsed notch")
                    if theme.glass != nil { try checkLight(theme, run, shell, "style-\(style)-\(name)-collapsed-glass", "\(style), \(name), collapsed") }
                    Motion.fromKeyboard { shell.open(keyboard: false, recordAction: false); shell.selectTab("home") }
                    let content = shell.panel.contentView
                    run.notch("style-\(style)-\(name)")
                    try require(views(in: content).contains { ($0 as? FillView)?.fill == Palette.color(theme.card) }, "\(style): no card in its color")
                    try require((find("tab-home", in: content) as? NSButton)?.contentTintColor == Palette.color(theme.glassAccent ?? theme.accent), "\(style): the selected tab is not in its accent")
                    try checkPixels(theme, shell.surface, "\(style), \(name), open")
                    if theme.glass != nil {
                        try checkLight(theme, run, shell, "style-\(style)-\(name)-glass", "\(style), \(name), open")
                        try checkGlass(theme, shell, "\(style), \(name)")
                    } else {
                        try require(shell.surface.outlineColor == Palette.color(theme.border).cgColor && !views(in: content).contains { ($0 as? FillView)?.insetOutline != nil }
                                    && shell.surface.gradient?.reflection == nil && Palette.textSecondary == Palette.rgb(0xA1A1AD),
                                    "\(style), \(name): a flat style drew glass")
                    }
                }
            }
        }
        try choose(NotchTheme.defaultStyle)
        try require(([shell.surface] + shell.satellites.values.map(\.surface)).allSatisfy { $0.gradient == nil }, "Default left a gradient on a notch")
        try require([Palette.surface, Palette.card, Palette.stroke, Palette.strokeStrong, Palette.accent] == standard, "Default did not bring the colors back")
        run.log("style", ["satellites=\(shell.satellites.count)"])
        run.pass("style")
    }

    private static func opacity(_ theme: NotchTheme) -> Int { Palette.opacity(theme) }

    /// The open panel's glass (spec/themes.md, Glass), read from the layers that draw it: a view's picture leaves masked
    /// layers out, and the backdrop is the compositor's, so neither is in a snapshot.
    private static func checkGlass(_ theme: NotchTheme, _ shell: ShellController, _ phase: String) throws {
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("style", "\(phase): \(message)") }
        }
        func views(in view: NSView?) -> [NSView] { view.map { [$0] + $0.subviews.flatMap { views(in: $0) } } ?? [] }
        func near(_ a: CGFloat, _ b: CGFloat) -> Bool { abs(a - b) < 0.01 }
        guard let glass = theme.glass else { return }
        let surface = shell.surface
        guard let edges = surface.edges, surface.outlined else { throw NativeSmokeTest.Failure("style", "\(phase): no rim on the open panel") }
        let shape = surface.local(surface.shapeRect), strip: CGFloat = surface.housing ? surface.band : 0
        try require(surface.outlineColor == nil, "the flat outline is drawn over the rim")
        try require(edges.rimFill.colors as? [CGColor] == [glass.rimStart, glass.rimEnd].map { Palette.color($0).cgColor }, "the rim is not rimStart to rimEnd")
        try require(abs(Double(edges.rim.opacity) - glass.rimAlpha) < 0.001 && abs(Double(edges.glow.opacity) - glass.glowAlpha) < 0.001, "the rim or glow alpha is not the sheen's")
        let height = edges.rimFill.bounds.height
        try require(near(edges.rimFill.startPoint.y * height, shape.maxY - strip) && near(edges.rimFill.endPoint.y * height, shape.minY), "the rim does not span the panel below the strip")
        try require(near(edges.layer.frame.maxY, surface.housing ? shape.maxY - strip : edges.rimFill.bounds.height), "the edges reach into the camera housing's strip")
        try checkLayers(glass, surface, phase)
        try require(Palette.textSecondary == Palette.color(NotchTheme.Glass.secondaryText) && Palette.textTertiary == Palette.color(NotchTheme.Glass.tertiaryText),
                    "glass text is not lightened")
        try require(Palette.accent == Palette.color(theme.glassAccent ?? theme.accent), "the accent is not the glass accent")
        if let backdrop = surface.glassBackdrop {
            let clipped = backdrop.clip.path?.boundingBoxOfPath ?? .null
            try require(backdrop.effect.blendingMode == .behindWindow && [clipped.minX - shape.minX, clipped.maxX - shape.maxX, clipped.minY - shape.minY, clipped.maxY - shape.maxY].allSatisfy { abs($0) < 0.01 },
                        "the backdrop is not clipped to the panel")
            try require(!surface.housing || near(backdrop.frame.maxY, shape.maxY - strip), "the backdrop reaches into the camera housing's strip")
        } else {
            try require(!GlassBackdrop.isAvailable || DisplayOptions.reduceTransparency, "no backdrop")
        }
        try require(views(in: shell.panel.contentView).contains { ($0 as? FillView)?.insetOutline != nil }, "no inset card")

        // The pointer light follows the pointer over the open panel and is gone when it leaves; reduced motion has none.
        let point = NSPoint(x: shape.midX, y: shape.minY + 20)
        let inWindow = surface.world.convert(point, to: nil)
        func lit() -> Bool { !edges.light.isHidden }
        // The system's Reduce motion leaves the light off whatever QNotch's own setting says.
        if Motion.enabled {
            surface.pointerMoved(to: inWindow)
            try require(lit() && near(edges.light.position.x, point.x) && near(edges.light.position.y, point.y), "the pointer light does not follow the pointer")
            surface.pointerMoved(to: nil)
            try require(!lit(), "the pointer light stays after the pointer left")
        }
        let reduced = Motion.userReduced
        shell.updateGeneral { $0.reduceMotion = true }
        surface.pointerMoved(to: inWindow)
        try require(!lit() && !surface.lightsPointer, "the pointer light shows with reduced motion")
        shell.updateGeneral { $0.reduceMotion = reduced }

        // Reduced transparency: no backdrop and the tint at 100; rim, glow and inset cards stay.
        defer {
            DisplayOptions.reduceTransparencyOverride = false
            DisplayOptions.increaseContrastOverride = false
            shell.displayOptionsChanged()
        }
        DisplayOptions.reduceTransparencyOverride = true
        shell.displayOptionsChanged()
        try require(surface.glassBackdrop == nil && surface.edges != nil && surface.gradient?.reflection != nil, "reduced transparency kept the backdrop or lost the rim or reflection")
        try require((surface.gradient?.fill.colors as? [CGColor])?.allSatisfy { $0.alpha == 1 } == true, "reduced transparency left the tint see-through")
        try require(views(in: shell.panel.contentView).contains { ($0 as? FillView)?.insetOutline != nil }, "reduced transparency lost the inset cards")
        DisplayOptions.reduceTransparencyOverride = false

        // Increased contrast: the version 1 values at opacity 100 with the strong border as the outline, and nothing else.
        DisplayOptions.increaseContrastOverride = true
        shell.displayOptionsChanged()
        try require(surface.edges == nil && surface.glassBackdrop == nil && surface.gradient?.reflection == nil, "increased contrast kept the rim, the reflection or the backdrop")
        try require(Palette.textSecondary == Palette.rgb(0xA1A1AD) && Palette.textTertiary == Palette.rgb(0x6F6F7B) && Palette.accent == Palette.color(theme.accent),
                    "increased contrast kept the glass text or accent")
        try require(surface.outlineColor == Palette.color(theme.border.mix(.white, 0.12)).cgColor, "increased contrast does not outline in the strong border")
        try require((surface.gradient?.fill.colors as? [CGColor])?.allSatisfy { $0.alpha == 1 } == true, "increased contrast left the tint see-through")
        try require(!views(in: shell.panel.contentView).contains { ($0 as? FillView)?.insetOutline != nil }, "increased contrast kept an inset card")
    }

    /// The reflection's and the catchlights' layers (spec/themes.md, Reflection and Edges): their colors, where their ends
    /// are for the shape now, and the collapsed boost. Checked from the layers, since nothing here can be read back from the
    /// compositor; `checkLight` checks what they draw.
    private static func checkLayers(_ glass: NotchTheme.Glass, _ surface: NotchSurfaceView, _ phase: String) throws {
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("style", "\(phase): \(message)") }
        }
        func near(_ a: CGPoint, _ b: CGPoint) -> Bool { abs(a.x - b.x) < 0.001 && abs(a.y - b.y) < 0.001 }
        guard let gradient = surface.gradient, let reflection = gradient.reflection else { throw NativeSmokeTest.Failure("style", "\(phase): no reflection") }
        let sublayers = gradient.layer.sublayers ?? []
        guard let tint = sublayers.firstIndex(of: gradient.fill), let light = sublayers.firstIndex(of: reflection.layer),
              let housing = sublayers.firstIndex(of: gradient.housing) else { throw NativeSmokeTest.Failure("style", "\(phase): the reflection is not in the tint's container") }
        try require(tint < light && light < housing, "the reflection is not between the tint and the camera housing's black")
        let shape = surface.local(surface.shapeRect), band: CGFloat? = surface.housing ? surface.band : nil, size = reflection.wash.bounds.size
        let ends = GlassReflection.ends(shape, band: band)
        for (name, layer) in [("wash", reflection.wash), ("highlight", reflection.highlight), ("satin", reflection.satin), ("bevel", reflection.bevel)] {
            guard let end = ends[name] else { continue }
            try require(near(layer.startPoint, CGPoint(x: end.start.x / size.width, y: end.start.y / size.height))
                        && near(layer.endPoint, CGPoint(x: end.end.x / size.width, y: end.end.y / size.height)), "the \(name) does not follow the shape")
        }
        try require(reflection.wash.type == .radial && reflection.highlight.type == .radial && reflection.satin.type == .axial, "the lights are not radial and axial gradients")
        try require((reflection.wash.colors?.count ?? 0) >= 5 && (reflection.satin.colors?.count ?? 0) >= 5, "a falloff has fewer than five stops")
        let collapsed = !surface.outlined, boost = collapsed ? 1 : 1 / NotchTheme.Glass.collapsedBoost
        try require(abs(Double(reflection.wash.opacity) - boost) < 0.001 && abs(Double(reflection.highlight.opacity) - boost) < 0.001
                    && reflection.satin.opacity == 1, "Wash and Highlight are not \(collapsed ? "1.25 times as strong collapsed" : "at their alphas open")")
        let peak = (reflection.wash.colors as? [CGColor])?.first?.alpha ?? 0
        try require(abs(Double(peak) - glass.alpha(.wash, collapsed: true)) < 0.002, "Wash's center alpha is \(peak)")
        guard collapsed == false, let edges = surface.edges, let edge = surface.edgePath else { return }
        let catchlights = GlassEdges.catchlights(shape, edge: edge, band: band), rim = edges.rimFill.bounds.size
        for (name, layer, center) in [("top-left", edges.upperCatchlight, catchlights.upper), ("bottom-right", edges.lowerCatchlight, catchlights.lower)] {
            try require(layer.type == .radial && near(layer.startPoint, CGPoint(x: center.x / rim.width, y: center.y / rim.height))
                        && near(layer.endPoint, CGPoint(x: (center.x + catchlights.radius) / rim.width, y: (center.y + catchlights.radius) / rim.height)),
                        "the \(name) catchlight is not at the outline's corner")
        }
        // Where the outline comes nearest each corner, wherever that is: beside a camera housing the sides stand
        // `DisplayLayout.flare` in, so it is not a fixed distance from the corner.
        let top = shape.maxY - (band ?? 0)
        for (name, center, corner) in [("top-left", catchlights.upper, CGPoint(x: shape.minX, y: top)), ("bottom-right", catchlights.lower, CGPoint(x: shape.maxX, y: shape.minY))] {
            if let problem = nearestProblem(center, on: edge, to: corner) { try require(false, "the \(name) catchlight \(problem)") }
        }
        try require(catchlights.upper.y <= top + 0.01, "the top-left catchlight is in the camera housing's strip")
    }

    /// Why `point` is not the point of `edge` nearest `corner`, or nil when it is, checked against Core Graphics' own stroke of
    /// the path rather than by following it the way `GlassEdges.nearest` does: `point` is within 0.25 of the outline, and no
    /// point of the outline is 0.65 or more nearer `corner`. A 0.5-wide stroke of an outline point that near would cover one
    /// of the points 0.25 apart probed within `distance - 0.4` of the corner; the stroke at `point` itself stays out of them.
    static func nearestProblem(_ point: CGPoint, on edge: CGPath, to corner: CGPoint) -> String? {
        let stroke = edge.copy(strokingWithWidth: 0.5, lineCap: .round, lineJoin: .round, miterLimit: 10)
        guard stroke.contains(point) else { return String(format: "at %.2f, %.2f is not on the outline", point.x, point.y) }
        let distance = hypot(point.x - corner.x, point.y - corner.y), reach = distance - 0.4, step: CGFloat = 0.25
        // Most of the probes round a corner lie outside the outline's bounds: skip those without asking the stroke.
        let bounds = stroke.boundingBoxOfPath
        guard reach > 0 else { return nil }
        let count = Int(reach / step)
        for i in -count...count {
            for j in -count...count {
                let dx = CGFloat(i) * step, dy = CGFloat(j) * step
                let probe = CGPoint(x: corner.x + dx, y: corner.y + dy)
                guard dx * dx + dy * dy <= reach * reach, bounds.contains(probe), stroke.contains(probe) else { continue }
                return String(format: "is %.2f from the corner, but the outline passes %.2f from it", distance, hypot(dx, dy))
            }
        }
        return nil
    }

    /// The surface as it shows, with what a view's own picture leaves out (spec/themes.md, Glass): the tint, with the reflection
    /// and the bevel when `light` is on, in the shape's clip; the rim and its catchlights on the open panel's outline; then the
    /// content. Neither the glow nor the compositor's backdrop is in it.
    private static func composite(_ surface: NotchSurfaceView, light: Bool) throws -> Picture {
        guard let gradient = surface.gradient, let shape = surface.shapePath else { throw NativeSmokeTest.Failure("style", "no tint to draw") }
        // The content alone: everything drawn here comes from the layers below.
        let layers = [gradient.layer, surface.edges?.layer].compactMap { $0 }
        let shown = layers.map(\.isHidden), backdrop = surface.glassBackdrop?.isHidden
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layers.forEach { $0.isHidden = true }
        surface.glassBackdrop?.isHidden = true
        CATransaction.commit()
        let content: CGImage
        do {
            defer {
                CATransaction.begin()
                CATransaction.setDisableActions(true)
                zip(layers, shown).forEach { $0.isHidden = $1 }
                if let backdrop { surface.glassBackdrop?.isHidden = backdrop }
                CATransaction.commit()
            }
            content = try ShellController.image(of: surface)
        }
        let scale = CGFloat(content.width) / max(1, surface.bounds.width)
        guard let picture = Picture(width: content.width, height: content.height) else { throw NativeSmokeTest.Failure("style", "no canvas") }
        let context = picture.context
        context.scaleBy(x: scale, y: scale)
        context.saveGState()
        let origin = surface.world.frame.origin
        context.translateBy(x: origin.x, y: origin.y)
        context.saveGState()
        context.addPath(shape)
        context.clip()
        let mask = gradient.layer.mask, reflected = gradient.reflection?.layer.isHidden ?? true
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        gradient.layer.mask = nil
        gradient.reflection?.layer.isHidden = !light
        gradient.layer.render(in: context)
        gradient.layer.mask = mask
        gradient.reflection?.layer.isHidden = reflected
        CATransaction.commit()
        context.restoreGState()
        if light, surface.outlined, let edges = surface.edges { edges.drawRim(in: context) }
        context.restoreGState()
        context.draw(content, in: surface.bounds)
        return picture
    }

    /// An 8-bit sRGB canvas, premultiplied, R G B A in memory, rows from the top. Its pixels are read from its own bytes, so
    /// they are the sRGB values its image (and the written PNG) holds: no color conversion on the way.
    struct Picture {
        let context: CGContext

        init?(width: Int, height: Int) {
            guard width > 0, height > 0, let space = CGColorSpace(name: CGColorSpace.sRGB),
                  let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                          bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue),
                  context.bitsPerPixel == 32 else { return nil }
            self.context = context
        }

        var image: CGImage? { context.makeImage() }

        /// Straight red, green and blue (0 to 255) and alpha (0 to 1) of column `x`, row `y` counted from the top; nil outside.
        /// A fully clear pixel is 0 0 0 @0.
        func pixel(x: Int, y: Int) -> [Double]? {
            guard x >= 0, y >= 0, x < context.width, y < context.height, let data = context.data else { return nil }
            let offset = y * context.bytesPerRow + x * 4
            let bytes = (0..<4).map { Double(data.load(fromByteOffset: offset + $0, as: UInt8.self)) }
            guard bytes[3] > 0 else { return [0, 0, 0, 0] }
            return bytes.prefix(3).map { min(255, $0 * 255 / bytes[3]) } + [bytes[3] / 255]
        }
    }

    /// The reflection, the bevel and (open) the bottom-right catchlight as drawn: each point of the lit picture is the tint
    /// alone at that point with the spec's lights laid over it by source-over, within 6 of 255 per channel. Points sit where
    /// no content is: 3 inside the leading side, the middle of the bottom edge, and the outline. The lit picture is written.
    private static func checkLight(_ theme: NotchTheme, _ run: SnapshotRun, _ shell: ShellController, _ name: String, _ phase: String) throws {
        func require(_ value: Bool, _ message: String) throws {
            if !value { throw NativeSmokeTest.Failure("style", "\(phase): \(message)") }
        }
        let surface = shell.surface
        guard let glass = theme.glass, let window = surface.window else { return }
        // The pointer light only shows under the pointer; these pictures have none.
        surface.pointerMoved(to: nil)
        let litImage = try composite(surface, light: true), plainImage = try composite(surface, light: false)
        guard let lit = litImage.image else { throw NativeSmokeTest.Failure("style", "\(phase): no picture") }
        run.write(name, shell.panel.contentView, picture: lit)
        let scale = CGFloat(lit.width) / max(1, surface.bounds.width)
        let shape = surface.shapeRect.offsetBy(dx: -window.frame.minX, dy: -window.frame.minY)
        let band: CGFloat = surface.housing ? surface.band : 0, top = shape.maxY - band
        let w = Double(shape.width), h = Double(max(1, top - shape.minY)), collapsed = !surface.outlined
        /// Straight color (0 to 255) and alpha (0 to 1) of the pixel holding `point`, and the point at that pixel's center.
        func pixel(_ image: Picture, _ point: CGPoint) -> (color: [Double], at: CGPoint)? {
            let x = Int(point.x * scale), y = Int((surface.bounds.height - point.y) * scale)
            guard let found = image.pixel(x: x, y: y) else { return nil }
            let center = CGPoint(x: (CGFloat(x) + 0.5) / scale, y: surface.bounds.height - (CGFloat(y) + 0.5) / scale)
            return (found, center)
        }
        /// `color` over `under` by source-over, both straight.
        func over(_ under: [Double], _ color: NotchTheme.Color, _ alpha: Double) -> [Double] {
            let total = alpha + under[3] * (1 - alpha)
            guard total > 0 else { return under }
            let light = [color.red, color.green, color.blue].map(Double.init)
            return (0..<3).map { (alpha * light[$0] + under[3] * (1 - alpha) * under[$0]) / total } + [total]
        }
        func expect(_ point: CGPoint, _ what: String, bevel: Bool = false) throws {
            guard let base = pixel(plainImage, point), let found = pixel(litImage, point) else { throw NativeSmokeTest.Failure("style", "\(phase): no pixel for the \(what)") }
            let x = Double(base.at.x - shape.minX), y = Double(top - base.at.y)
            var wanted = base.color
            for light in glass.reflection(x: x, y: y, width: w, height: h, collapsed: collapsed) { wanted = over(wanted, light.color, light.alpha) }
            if bevel {
                let depth = Double(base.at.y - shape.minY)
                wanted = over(wanted, glass.bevelColor, glass.bevelAlpha * max(0, 1 - depth / NotchTheme.Glass.bevelWidth))
            }
            let close = zip(found.color.prefix(3), wanted.prefix(3)).allSatisfy { abs($0 - $1) <= 6 } && abs(found.color[3] - wanted[3]) <= 0.03
            let text = { (values: [Double]) in values.prefix(3).map { String(Int($0.rounded())) }.joined(separator: " ") + " @" + String(format: "%.2f", values[3]) }
            try require(close, "the \(what) draws \(text(found.color)) over the tint's \(text(base.color)), expected \(text(wanted))")
            // A light that draws nothing would pass where it is faint; where it is strong it has to show.
            if zip(wanted.prefix(3), base.color.prefix(3)).contains(where: { abs($0 - $1) >= 6 }) {
                try require(zip(found.color.prefix(3), base.color.prefix(3)).contains { abs($0 - $1) >= 3 }, "the \(what) does not show")
            }
        }
        let start = surface.housing ? band + SurfaceGradient.housingFade : 0
        // Beside a camera housing the collapsed notch is all black: nothing of the glass shows.
        guard shape.height > start + 60 || start == 0 else { return }
        let side = shape.minX + (surface.integrated ? DisplayLayout.flare : 0) + 3
        for fraction in [0.35, 0.65] { try expect(CGPoint(x: side, y: shape.maxY - start - (shape.height - start) * CGFloat(fraction)), "reflection at \(Int(fraction * 100))%") }
        try expect(CGPoint(x: shape.midX, y: shape.minY + 1.75), "lower bevel", bevel: true)
        guard !collapsed, let edge = surface.edgePath else { return }
        // The bottom-right catchlight is brighter than the rim in the middle of the bottom edge.
        let origin = surface.world.frame.origin
        let corner = GlassEdges.catchlights(surface.local(surface.shapeRect), edge: edge, band: surface.housing ? surface.band : nil).lower
        func brightness(_ point: CGPoint) -> Double { pixel(litImage, point).map { ($0.color[0] + $0.color[1] + $0.color[2]) / 765 } ?? 0 }
        let lowerLight = brightness(CGPoint(x: corner.x + origin.x, y: corner.y + origin.y)), rim = brightness(CGPoint(x: shape.midX, y: shape.minY + 0.75))
        try require(lowerLight > rim + 0.08, String(format: "the bottom-right catchlight (%.2f) is not brighter than the rim (%.2f)", lowerLight, rim))
    }

    /// The drawn background 3 points inside the shape's leading side, where no content is: black beside a camera housing, the
    /// gradient elsewhere.
    private static func checkPixels(_ theme: NotchTheme, _ surface: NotchSurfaceView, _ phase: String) throws {
        guard let gradient = surface.gradient, let window = surface.window, gradient.housing.isHidden == !surface.housing else { throw NativeSmokeTest.Failure("style", "\(phase): no gradient, or not the camera housing's black") }
        // A view's picture may leave a masked layer out. Every point read here is inside the shape, so the mask changes nothing.
        let mask = gradient.layer.mask
        gradient.layer.mask = nil
        // The tint alone: the reflection and the edges lie on top of it (checkLight checks them), and the backdrop is the
        // compositor's.
        let hidden = [surface.edges?.layer.isHidden ?? true, surface.glassBackdrop?.isHidden ?? true, gradient.reflection?.layer.isHidden ?? true]
        surface.edges?.layer.isHidden = true
        surface.glassBackdrop?.isHidden = true
        gradient.reflection?.layer.isHidden = true
        defer {
            gradient.layer.mask = mask
            surface.edges?.layer.isHidden = hidden[0]
            surface.glassBackdrop?.isHidden = hidden[1]
            gradient.reflection?.layer.isHidden = hidden[2]
        }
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
