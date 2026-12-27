import AppKit
import SwiftUI

/// Blot, the island's pet: a drop of the island itself. Drawn on a 300 × 145 grid, the same on
/// Windows and Android.
struct BlotView: View {
    /// Laughing eyes and a quicker sway.
    var happy: Bool
    var width: CGFloat

    @State private var lean: CGFloat = -0.07

    init(happy: Bool, width: CGFloat) {
        self.happy = happy
        self.width = width
    }

    /// Stands still when "Reduce motion" is on.
    private var moves: Bool { !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

    var body: some View {
        ZStack(alignment: .topLeading) {
            drop
                .modifier(Lean(amount: moves ? lean : 0))
            BlotShapes.island.fill(Color.black)
        }
        .frame(width: 300, height: 145)
        .scaleEffect(width / 300, anchor: .topLeading)
        .frame(width: width, height: width * 145 / 300, alignment: .topLeading)
        .onAppear { sway() }
        .onChangeCompat(of: happy) { _ in sway() }
        .accessibility(hidden: true)
    }

    private var drop: some View {
        ZStack(alignment: .topLeading) {
            BlotShapes.body.fill(Color.black)
            BlotShapes.shine.stroke(Color.white.opacity(0.35), style: StrokeStyle(lineWidth: 5, lineCap: .round))
            BlotShapes.smile.stroke(Color.white, style: StrokeStyle(lineWidth: 3.5, lineCap: .round))
            if happy {
                BlotShapes.laugh.stroke(Color.white, style: StrokeStyle(lineWidth: 4, lineCap: .round))
            } else {
                Ticker(every: 0.15, paused: !moves) { context in
                    eyes.scaleEffect(x: 1, y: closed(at: context.date) ? 0.1 : 1, anchor: UnitPoint(x: 0.5, y: 91.0 / 145))
                }
            }
        }
        .frame(width: 300, height: 145, alignment: .topLeading)
    }

    private var eyes: some View {
        ZStack(alignment: .topLeading) {
            BlotShapes.whites.fill(Color.white)
            BlotShapes.pupils.fill(Color.black)
        }
        .frame(width: 300, height: 145, alignment: .topLeading)
    }

    /// A short blink every four and a half seconds.
    private func closed(at date: Date) -> Bool {
        moves && date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 4.5) < 0.15
    }

    private func sway() {
        guard moves else { return }
        lean = -0.07
        withAnimation(Animation.easeInOut(duration: happy ? 0.7 : 2.2).repeatForever(autoreverses: true)) { lean = 0.07 }
    }
}

/// Leans sideways from the island's edge. Turning would open a gap where the drop joins it.
private struct Lean: GeometryEffect {
    var amount: CGFloat

    var animatableData: CGFloat {
        get { amount }
        set { amount = newValue }
    }

    func effectValue(size: CGSize) -> ProjectionTransform {
        ProjectionTransform(CGAffineTransform(a: 1, b: 0, c: amount, d: 1, tx: -34 * amount, ty: 0))
    }
}

private enum BlotShapes {
    static let island = Path { p in
        p.move(to: at(52, 0))
        p.addCurve(to: at(62, 10), control1: at(60, 0), control2: at(62, 4))
        p.addLine(to: at(62, 20))
        p.addCurve(to: at(78, 34), control1: at(62, 30), control2: at(68, 34))
        p.addLine(to: at(222, 34))
        p.addCurve(to: at(238, 20), control1: at(232, 34), control2: at(238, 30))
        p.addLine(to: at(238, 10))
        p.addCurve(to: at(248, 0), control1: at(238, 4), control2: at(240, 0))
        p.closeSubpath()
    }

    static let body = Path { p in
        p.move(to: at(92, 33))
        p.addCurve(to: at(124, 62), control1: at(120, 34), control2: at(128, 44))
        p.addCurve(to: at(114, 98), control1: at(116, 74), control2: at(112, 86))
        p.addCurve(to: at(150, 130), control1: at(117, 121), control2: at(132, 130))
        p.addCurve(to: at(186, 98), control1: at(168, 130), control2: at(183, 121))
        p.addCurve(to: at(176, 62), control1: at(188, 86), control2: at(184, 74))
        p.addCurve(to: at(208, 33), control1: at(172, 44), control2: at(180, 34))
        p.closeSubpath()
    }

    static let shine = Path { p in
        p.move(to: at(124, 92))
        p.addQuadCurve(to: at(130, 75), control: at(125, 82))
    }

    static let smile = Path { p in
        p.move(to: at(145, 108))
        p.addQuadCurve(to: at(157, 108), control: at(151, 114))
    }

    static let laugh = Path { p in
        p.move(to: at(131, 95))
        p.addQuadCurve(to: at(145, 95), control: at(138, 85))
        p.move(to: at(157, 95))
        p.addQuadCurve(to: at(171, 95), control: at(164, 85))
    }

    static let whites = Path { p in
        p.addEllipse(in: CGRect(x: 130, y: 81, width: 16, height: 20))
        p.addEllipse(in: CGRect(x: 156, y: 81, width: 16, height: 20))
    }

    static let pupils = Path { p in
        p.addEllipse(in: CGRect(x: 136, y: 89, width: 8, height: 8))
        p.addEllipse(in: CGRect(x: 158, y: 89, width: 8, height: 8))
    }

    private static func at(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: x, y: y) }
}
