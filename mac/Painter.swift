import AppKit

enum Look { case key, main, outline, icon }

struct Button {
    var id: String, text = "", tip = "", look = Look.key, pressed = false, disabled = false
    var flex: CGFloat = 0, width: CGFloat = 0, rect = CGRect.zero
}

/// 한 번 그릴 때 필요한 값
struct Scene {
    var clock = "5:00", phase = Phase.normal, red = false, dim = false, full = false, compact = false, tools = true, muted = false
    var unit: CGFloat = 1, progress: CGFloat = 1, hover: String?, down: String?, buttons: [Button] = []
}

/// 크기는 ../windows/Drawing.cs와 같은 값을 쓴다. unit은 창 크기 배율. 좌표는 왼쪽 위가 0이다.
enum Painter {
    static let light = hex(0xf4f4f1), dark = hex(0x111214), red = hex(0xf0281c)
    static func hex(_ rgb: Int, _ alpha: CGFloat = 1) -> NSColor { NSColor(srgbRed: CGFloat(rgb >> 16 & 255) / 255, green: CGFloat(rgb >> 8 & 255) / 255, blue: CGFloat(rgb & 255) / 255, alpha: alpha) }
    static func clockFont(_ size: CGFloat) -> NSFont { NSFont(name: "Pretendard-Bold", size: size) ?? .systemFont(ofSize: size, weight: .bold) }
    static func textFont(_ size: CGFloat) -> NSFont { NSFont(name: "Pretendard-SemiBold", size: size) ?? .systemFont(ofSize: size, weight: .semibold) }
    static func width(_ text: String, _ font: NSFont) -> CGFloat { (text as NSString).size(withAttributes: [.font: font]).width }

    static func size(compact: Bool, unit u: CGFloat) -> CGSize { compact ? CGSize(width: 176 * u, height: 84 * u) : CGSize(width: 304 * u, height: 208 * u) }

    /// 단추 자리를 정한다. 두 줄: 시간 고르기, 조작.
    static func place(_ presets: [Button], _ actions: [Button], in size: CGSize, full: Bool, unit u: CGFloat) -> [Button] {
        let w = full ? 416 * u : size.width - 2 * u, x = full ? (size.width - w) / 2 : u, high = (full ? 44.8 : 36) * u
        let first: CGFloat, second: CGFloat
        if full { second = size.height * 0.96 - 8 * u - high; first = second - 9.6 * u - high } else {
            // 시계와 막대 아래 남은 자리에 두 줄을 같은 간격으로 놓는다.
            let top = (1 + 78.4 + 3.2 + 6.4) * u, gap = (size.height - u - 8 * u - top - 2 * high) / 3
            first = top + gap; second = first + high + gap
        }
        func row(_ list: [Button], _ y: CGFloat) -> [Button] {
            let gap = 5.6 * u, room = w - 24 * u - gap * CGFloat(list.count - 1) - list.reduce(0) { $0 + $1.width }, flex = list.reduce(0) { $0 + $1.flex }
            var at = x + 12 * u
            return list.map { var b = $0; b.rect = CGRect(x: at, y: y, width: b.width + (flex > 0 ? room * b.flex / flex : 0), height: high); at = b.rect.maxX + gap; return b }
        }
        return row(presets, first) + row(actions, second)
    }

    static func draw(_ v: Scene, in size: CGSize) {
        let u = v.unit, w = size.width, h = size.height, isRed = v.red || v.phase == .over, warn = !isRed && v.phase == .warn
        let bg = isRed ? hex(0xc4261d) : dark, line = hex(isRed ? 0xe0675f : 0x34363b), key = hex(isRed ? 0xa51d15 : 0x24262a), mark = isRed ? NSColor.white : warn ? hex(0xffc247) : light
        if v.full { bg.setFill(); CGRect(origin: .zero, size: size).fill() } else { box(CGRect(origin: .zero, size: size), 16 * u, bg, line, u) }

        let long = v.clock.count > 5, em: CGFloat, clock: CGRect, bar: CGRect
        if v.full {
            em = min(w * (long ? 0.26 : 0.32), h * 0.6)
            let top = (h - em - h * 0.032) / 2
            clock = CGRect(x: 0, y: top, width: w, height: em); bar = CGRect(x: w * 0.15, y: top + em + h * 0.02, width: w * 0.7, height: h * 0.012)
        } else {
            let ch = (v.compact ? 70.4 : 78.4) * u
            em = (long ? 43.2 : 56) * u
            clock = CGRect(x: u, y: u, width: w - 2 * u, height: ch); bar = CGRect(x: 15.4 * u, y: u + ch, width: w - 30.8 * u, height: 3.2 * u)
        }
        digits(v.clock, clock, em, mark.withAlphaComponent(v.dim ? 0.15 : 1))
        box(bar, bar.height / 2, line)
        if v.progress > 0 {
            NSGraphicsContext.saveGraphicsState()
            CGRect(x: bar.minX, y: bar.minY - 1, width: bar.width * v.progress, height: bar.height + 2).clip()
            box(bar, bar.height / 2, mark)
            NSGraphicsContext.restoreGraphicsState()
        }
        if v.tools { let font = textFont((v.full ? 16 : 13.1) * u); for b in v.buttons { button(b, v, font, key, line) } }
    }

    private static func button(_ b: Button, _ v: Scene, _ font: NSFont, _ key: NSColor, _ line: NSColor) {
        let u = v.unit, alpha: CGFloat = b.disabled ? 0.4 : 1, bright = b.look == .main || b.pressed
        let r = v.down == b.id && !b.disabled ? b.rect.offsetBy(dx: 0, dy: u) : b.rect
        let fill = bright ? light : b.look == .key ? key : nil, edge = v.hover == b.id && !b.disabled ? hex(0xf4f4f1, 0.67) : b.look == .outline ? line : nil
        box(r, 8.8 * u, fill?.withAlphaComponent(alpha), edge.map { $0.withAlphaComponent($0.alphaComponent * alpha) }, u)
        let ink = (bright ? dark : light).withAlphaComponent(alpha)
        if b.look != .icon {
            let text = NSAttributedString(string: b.text, attributes: [.font: font, .foregroundColor: ink]), s = text.size()
            text.draw(at: CGPoint(x: r.midX - s.width / 2, y: r.midY - s.height / 2)); return
        }
        NSGraphicsContext.saveGraphicsState()
        let k = 19.2 * u / 24, move = NSAffineTransform()
        move.translateX(by: r.midX - 12 * k, yBy: r.midY - 12 * k); move.scale(by: k); move.concat()
        ink.setStroke(); icon(b.id, v.muted).stroke()
        NSGraphicsContext.restoreGraphicsState()
    }

    /// 24×24 칸에 그린 그림
    private static func icon(_ id: String, _ muted: Bool) -> NSBezierPath {
        let p = NSBezierPath(); p.lineWidth = 1.8; p.lineCapStyle = .round; p.lineJoinStyle = .round
        func lines(_ v: CGFloat...) { p.move(to: CGPoint(x: v[0], y: v[1])); for i in stride(from: 2, to: v.count, by: 2) { p.line(to: CGPoint(x: v[i], y: v[i + 1])) } }
        func wave(_ x: CGFloat, _ radius: CGFloat, _ angle: CGFloat) { let arc = NSBezierPath(); arc.appendArc(withCenter: CGPoint(x: x, y: 12), radius: radius, startAngle: -angle, endAngle: angle); p.append(arc) }
        switch id {
        case "sound":
            lines(4, 9.5, 4, 14.5, 7.5, 14.5, 12, 18.5, 12, 5.5, 7.5, 9.5); p.close()
            if muted { lines(16, 9.5, 21, 14.5); lines(21, 9.5, 16, 14.5) } else { wave(12.561, 4.2, 45.6); wave(12.469, 7.8, 44.8) }
        case "size": lines(4, 17, 8.5, 7, 13, 17); lines(5.6, 13.5, 11.4, 13.5); lines(18, 8, 18, 16); lines(14.5, 12, 21.5, 12)
        case "full": lines(9, 4, 4, 4, 4, 9); lines(15, 4, 20, 4, 20, 9); lines(9, 20, 4, 20, 4, 15); lines(15, 20, 20, 20, 20, 15)
        default: lines(6, 6, 18, 18); lines(18, 6, 6, 18)
        }
        return p
    }

    /// 숫자마다 같은 폭을 주어 초가 바뀔 때 글자가 흔들리지 않게 한다.
    private static func digits(_ text: String, _ area: CGRect, _ em: CGFloat, _ color: NSColor) {
        let font = clockFont(em), digit = "0123456789".map { width(String($0), font) }.max()!, tight = 0.03 * em
        let widths = text.map { ($0.isNumber ? digit : width(String($0), font)) - tight }
        var x = area.midX - (widths.reduce(0, +) + tight) / 2
        let top = area.midY + font.capHeight / 2 - font.ascender
        for (c, w) in zip(text, widths) {
            let s = String(c), own = width(s, font)
            (s as NSString).draw(at: CGPoint(x: x + (w + tight - own) / 2, y: top), withAttributes: [.font: font, .foregroundColor: color]); x += w
        }
    }

    private static func box(_ r: CGRect, _ radius: CGFloat, _ fill: NSColor?, _ edge: NSColor? = nil, _ line: CGFloat = 0) {
        if let fill { fill.setFill(); NSBezierPath(roundedRect: r, xRadius: radius, yRadius: radius).fill() }
        if let edge { let p = NSBezierPath(roundedRect: r.insetBy(dx: line / 2, dy: line / 2), xRadius: radius - line / 2, yRadius: radius - line / 2); p.lineWidth = line; edge.setStroke(); p.stroke() }
    }

    /// 마지막 10초에 모니터 가장자리를 두르는 빨간 테두리. 안쪽으로 갈수록 옅어진다.
    static func drawCover(in size: CGSize) {
        let edge = max(14, size.width * 0.01), all = CGRect(origin: .zero, size: size), inner = all.insetBy(dx: edge, dy: edge)
        func strip(_ r: CGRect, _ from: CGFloat, _ angle: CGFloat) { // 가장자리에서 안쪽으로 옅어지는 띠
            let steps = 24, colors = (0...steps).map { i -> NSColor in let d = CGFloat(i) / CGFloat(steps); return red.withAlphaComponent(from * pow(1 - d, 2.2)) }
            NSGradient(colors: colors)?.draw(in: r, angle: angle)
        }
        let depth = size.width * 0.05
        NSGraphicsContext.saveGraphicsState(); inner.clip()
        strip(CGRect(x: inner.minX, y: inner.minY, width: depth, height: inner.height), 0.42, 0)
        strip(CGRect(x: inner.maxX - depth, y: inner.minY, width: depth, height: inner.height), 0.42, 180)
        strip(CGRect(x: inner.minX, y: inner.minY, width: inner.width, height: depth), 0.42, 90)
        strip(CGRect(x: inner.minX, y: inner.maxY - depth, width: inner.width, height: depth), 0.42, 270)
        NSGraphicsContext.restoreGraphicsState()
        let ring = NSBezierPath(rect: all); ring.appendRect(inner); ring.windingRule = .evenOdd; red.setFill(); ring.fill()
    }
}
