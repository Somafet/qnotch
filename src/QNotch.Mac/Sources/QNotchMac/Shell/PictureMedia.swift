import AppKit
import QNotchMacCore

/// Both the pill and the existing Now Playing image views use this composition. Work in the part's
/// own top-down coordinates, flipping only the images, so positive angles are clockwise.
enum PictureMedia {
    static func image(part: ThemePart, media: ThemePart.Media, base: CGImage, arm: CGImage?,
                      playback: PillPlayback?, ended: Bool, scale: CGFloat) -> CGImage? {
        let w = CGFloat(part.width), h = CGFloat(part.height)
        let bounds = CGRect(x: 0, y: 0, width: w, height: h)
        let width = Int(ceil(w * scale)), height = Int(ceil(h * scale))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        context.interpolationQuality = .high
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: CGFloat(width) / w, y: -CGFloat(height) / h)
        func draw(_ image: CGImage, in rect: CGRect) {
            context.saveGState()
            context.translateBy(x: rect.minX, y: rect.maxY)
            context.scaleBy(x: 1, y: -1)
            context.draw(image, in: CGRect(origin: .zero, size: rect.size))
            context.restoreGState()
        }
        draw(base, in: bounds)
        if let art = playback?.artwork?.cgImage(forProposedRect: nil, context: nil, hints: nil) {
            let circle = media.cover
            let factor = circle.width / CGFloat(min(art.width, art.height))
            let width = CGFloat(art.width) * factor, height = CGFloat(art.height) * factor
            context.saveGState()
            context.addEllipse(in: circle)
            context.clip()
            draw(art, in: CGRect(x: circle.midX - width / 2, y: circle.midY - height / 2, width: width, height: height))
            context.restoreGState()
        }
        guard let arm else { return context.makeImage() }
        let degrees = media.degrees(playing: playback?.playing == true && !ended, fraction: playback?.fraction)
        context.translateBy(x: media.pivot.x, y: media.pivot.y)
        context.rotate(by: degrees * .pi / 180)
        context.translateBy(x: -media.pivot.x, y: -media.pivot.y)
        draw(arm, in: bounds)
        return context.makeImage()
    }
}

/// Sample high-resolution pictures explicitly at the target pixel grid. In particular, rendering a
/// layer tree to a bitmap does not use Core Animation's mipmaps for a tiny picture.
enum PictureRaster {
    static func sample(_ image: CGImage, size: CGSize, scale: CGFloat) -> CGImage {
        let w = Int((size.width * scale).rounded()), h = Int((size.height * scale).rounded())
        guard w > 0, h > 0, image.width > w || image.height > h,
              let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return image }
        context.interpolationQuality = .high
        context.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return context.makeImage() ?? image
    }
}

/// Clip the rotating overlay to the same aspect-fit rectangle as the base. Only its transform
/// animates. The model layer is always at the target, so a snapshot has the settled angle.
final class PictureArm {
    struct Pose {
        let image: CGImage
        let size: CGSize
        let pivot: CGPoint
        let degrees: Double
    }

    private let clip = CALayer()
    private let arm = CALayer()
    private var target: Double?
    private var turn: (from: Double, start: CFTimeInterval)?
    private static let duration: CFTimeInterval = 0.24

    /// A newly attached layer may not yet have a presentation tree. Match the animation's
    /// cubic timing function in that case, including a second seek in the first transaction.
    private func displayed(at now: CFTimeInterval) -> Double? {
        guard let turn, let target else { return target }
        let t = min(1, max(0, (now - turn.start) / Self.duration))
        if t >= 1 { return target }
        if let position = arm.presentation()?.value(forKeyPath: "transform.rotation.z") as? NSNumber {
            return position.doubleValue
        }
        return turn.from + (target - turn.from) * t * t * (3 - 2 * t)
    }

    init() {
        clip.name = "picture.clip"
        clip.zPosition = 1
        clip.masksToBounds = true
        clip.addSublayer(arm)
        arm.minificationFilter = .trilinear
        arm.magnificationFilter = .linear
    }

    func show(_ pose: Pose?, on parent: CALayer?, animated: Bool, at now: CFTimeInterval = CACurrentMediaTime()) {
        guard let pose, let parent else { remove(); return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        defer { CATransaction.commit() }
        if clip.superlayer !== parent { parent.addSublayer(clip) }
        let bounds = parent.bounds
        let scale = min(bounds.width / pose.size.width, bounds.height / pose.size.height)
        let w = pose.size.width * scale, h = pose.size.height * scale
        clip.frame = CGRect(x: bounds.midX - w / 2, y: bounds.midY - h / 2, width: w, height: h)
        let pivot = CGPoint(x: pose.pivot.x / pose.size.width, y: 1 - pose.pivot.y / pose.size.height)
        arm.bounds = clip.bounds
        arm.anchorPoint = pivot
        arm.position = CGPoint(x: w * pivot.x, y: h * pivot.y)
        arm.contents = pose.image
        let angle = -pose.degrees * .pi / 180
        if !animated {
            turn = nil
            arm.removeAnimation(forKey: "turn")
        }
        guard angle != target else { return }
        let key = "transform.rotation.z"
        let from = displayed(at: now)
        arm.transform = CATransform3DMakeRotation(angle, 0, 0, 1)
        if animated, let from, w > 0, h > 0 {
            turn = (from, now)
            let animation = CABasicAnimation(keyPath: key)
            animation.fromValue = from
            animation.toValue = angle
            animation.duration = Self.duration
            animation.timingFunction = CAMediaTimingFunction(controlPoints: 1.0 / 3, 0, 2.0 / 3, 1)
            arm.add(animation, forKey: "turn")
        }
        target = angle
    }

    func remove() {
        arm.removeAllAnimations()
        arm.contents = nil
        target = nil
        turn = nil
        clip.removeFromSuperlayer()
    }
}

/// Retain the ordinary cover and clipping for when the segment is hidden.
final class PictureCoverView: NSImageView {
    var ordinary: NSImage?
    var ordinaryRadius: CGFloat = 0

    private let arm = PictureArm()
    private var pose: PictureArm.Pose?

    func show(_ composition: NSImage?, pose: PictureArm.Pose? = nil) {
        self.pose = pose
        layer?.cornerRadius = composition == nil ? ordinaryRadius : 0
        image = composition ?? ordinary
        arm.show(pose, on: layer, animated: Motion.moves && !isHiddenOrHasHiddenAncestor)
    }

    override func layout() {
        super.layout()
        arm.show(pose, on: layer, animated: Motion.moves && !isHiddenOrHasHiddenAncestor)
    }
}

/// Weakly mirror the first media part into the cover views. Their proportional scaling, size constraints,
/// compact visibility and hit testing are unchanged. Only a visible style holds a composed image.
final class PictureCovers {
    private let views = NSHashTable<PictureCoverView>.weakObjects()
    private var image: NSImage?
    private var pose: PictureArm.Pose?

    func attach(_ view: PictureCoverView) {
        views.add(view)
        view.show(image, pose: pose)
    }

    func show(_ composition: CGImage?, pose: PictureArm.Pose? = nil) {
        self.pose = pose
        image = composition.map { NSImage(cgImage: $0, size: .zero) }
        for view in views.allObjects { view.show(image, pose: pose) }
    }
}
