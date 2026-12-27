import SwiftUI

/// The logo as two thick pieces of glass: the halo floats above the pointer.
struct GlassMark: View {
    var width: CGFloat

    var body: some View {
        ZStack {
            Piece(shape: Pointer(), width: width)
            Piece(shape: Halo(), width: width)
        }
        .frame(width: width, height: width)
        .padding(.bottom, width / 9)   // as thick as the glass is
        .accessibilityHidden(true)
    }
}

/// One see-through piece, lit from above: the color it throws, its back, its walls, and the glass in front.
private struct Piece<Outline: Shape>: View {
    var shape: Outline
    var width: CGFloat

    var body: some View {
        let depth = width / 9, layers = Int(depth * 1.5)
        let light = Color(red: 1, green: 0.62, blue: 0.45), dark = Color(red: 0.85, green: 0.27, blue: 0.05)   // the app icon's
        ZStack {
            shape.fill(.coral).offset(y: depth * 1.5).blur(radius: width / 11).opacity(0.5)
            shape.fill(.coral.opacity(0.45)).offset(y: depth)
            ForEach((0...layers).reversed(), id: \.self) { layer in
                let far = CGFloat(layer) / CGFloat(layers)
                shape.stroke(dark.mix(with: light, by: far * far * 0.8).opacity(0.4), lineWidth: 1.5).offset(y: far * depth)
            }
            shape.stroke(light.opacity(0.8), lineWidth: width / 160).offset(y: depth)
            shape.fill(LinearGradient(colors: [light.opacity(0.75), .coral.opacity(0.6)], startPoint: .top, endPoint: .bottom)
                .shadow(.inner(color: .white.opacity(0.8), radius: width / 50, y: width / 70))
                .shadow(.inner(color: dark.opacity(0.7), radius: width / 24, y: -width / 30)))
            shape.fill(LinearGradient(stops: [.init(color: .white.opacity(0.5), location: 0.1), .init(color: .white.opacity(0.08), location: 0.5), .init(color: .clear, location: 0.51)], startPoint: .topLeading, endPoint: .bottomTrailing))
            Color.clear.glassEffect(.clear, in: shape)
            shape.stroke(LinearGradient(colors: [.white, .white.opacity(0.25), .white.opacity(0.7)], startPoint: .topLeading, endPoint: .bottomTrailing), lineWidth: max(0.8, width / 110))
        }
    }
}

// The outlines of Mark.svg, which is 400 wide and high.
nonisolated private struct Halo: Shape {
    func path(in rect: CGRect) -> Path {
        Path(ellipseIn: CGRect(x: 48, y: 22, width: 308, height: 112))
            .subtracting(Path(ellipseIn: CGRect(x: 84, y: 50, width: 236, height: 56)))
            .applying(.init(scaleX: rect.width / 400, y: rect.height / 400))
    }
}

nonisolated private struct Pointer: Shape {
    func path(in rect: CGRect) -> Path {
        var corners = Path()
        corners.addLines([(128, 180), (200, 228), (308, 176), (332, 212), (232, 284), (258, 346), (78, 366)].map { CGPoint(x: $0.0, y: $0.1) })
        corners.closeSubpath()
        return corners.union(corners.strokedPath(.init(lineWidth: 24, lineJoin: .round)))
            .applying(.init(scaleX: rect.width / 400, y: rect.height / 400))
    }
}
