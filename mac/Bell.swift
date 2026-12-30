import AppKit

/// 종소리. 윈도우용과 같은 음을 직접 계산해 만든다.
enum Bell {
    private static let one = make(1), three = make(3)

    static func ring(_ times: Int) { let s = times == 1 ? one : three; s?.stop(); s?.play() }

    static func wave(_ times: Int) -> Data {
        let rate = 44_100.0, count = Int(rate * (1.6 + Double(times - 1) * 0.55))
        var mix = [Double](repeating: 0, count: count)
        for n in 0..<times { for (freq, level) in [(1046.5, 0.35), (2093, 0.12), (3140, 0.05)] {
            let from = Int(rate * (0.03 + Double(n) * 0.55))
            for i in 0..<min(Int(rate * 1.5), count - from) {
                let t = Double(i) / rate, gain = t < 0.008 ? level * t / 0.008 : level * pow(0.0001 / level, min(1, (t - 0.008) / 1.392))
                mix[from + i] += gain * sin(2 * .pi * freq * t)
            }
        } }
        var d = Data()
        func tag(_ s: String) { d.append(contentsOf: s.utf8) }
        func num<T: FixedWidthInteger>(_ v: T) { withUnsafeBytes(of: v.littleEndian) { d.append(contentsOf: $0) } }
        tag("RIFF"); num(UInt32(36 + count * 2)); tag("WAVEfmt "); num(UInt32(16)); num(UInt16(1)); num(UInt16(1)); num(UInt32(rate)); num(UInt32(rate) * 2); num(UInt16(2)); num(UInt16(16)); tag("data"); num(UInt32(count * 2))
        for v in mix { num(Int16(max(-1, min(1, v)) * 32767)) }
        return d
    }
    private static func make(_ times: Int) -> NSSound? { NSSound(data: wave(times)) }
}
