import Foundation

enum Phase { case normal, warn, over }
enum Cue { case none, warn, end }

/// 시간 계산만 담당한다. ../windows/TimerCore.cs와 규칙이 같아야 한다. 단위는 모두 밀리초.
struct TimerCore {
    static let minute = 60_000.0, longest = 180 * minute
    private(set) var total = 5 * minute
    private var left = 5 * minute
    private var endAt: Double?

    init(total: Double = 5 * minute) { set(total) }
    var running: Bool { endAt != nil }
    /// 시작한 적이 없거나 처음으로 되돌린 상태
    var fresh: Bool { !running && left == total }

    mutating func set(_ value: Double) { total = min(Self.longest, max(Self.minute, value)); left = total; endAt = nil }
    func remaining(_ now: Double) -> Double { endAt.map { $0 - now } ?? left }
    mutating func start(_ now: Double) { if !running { endAt = now + left } }
    mutating func pause(_ now: Double) { if let end = endAt { left = end - now; endAt = nil } }
    mutating func toggle(_ now: Double) { if running { pause(now) } else { start(now) } }
    mutating func reset() { endAt = nil; left = total }

    /// 시작 전에는 발표 시간을 바꾸고, 진행 중에는 남은 시간만 늘리거나 줄인다.
    mutating func add(_ ms: Double, _ now: Double) {
        if fresh { set(total + ms); return }
        if ms < 0 && remaining(now) + ms <= 0 { return }
        if let end = endAt { endAt = end + ms } else { left += ms }
    }

    static func warnAt(_ total: Double) -> Double { total > minute ? minute : 10_000 }

    static func format(_ ms: Double) -> String {
        let over = ms <= -1000
        let s = over ? Int((-ms / 1000).rounded(.down)) : max(0, Int((ms / 1000).rounded(.up)))
        return (over ? "+" : "") + "\(s / 60):" + String(format: "%02d", s % 60)
    }

    static func phase(_ ms: Double, _ total: Double) -> Phase { ms <= 0 ? .over : ms <= warnAt(total) ? .warn : .normal }

    /// 마지막 10초 깜빡임. 0은 깜빡이는 구간이 아님, 1은 꺼진 순간, 2는 켜진 순간. 숫자가 바뀔 때마다 0.4초 켜진다.
    static func flash(_ ms: Double) -> Int { ms <= 0 || ms > 10_000 ? 0 : (10_000 - ms).truncatingRemainder(dividingBy: 1000) < 400 ? 2 : 1 }

    /// 직전 화면과 지금 사이에 알림 시점을 지났는지 본다.
    static func cue(_ before: Double, _ after: Double, _ total: Double) -> Cue {
        if before > 0 && after <= 0 { return .end }
        let w = warnAt(total)
        return before > w && after <= w ? .warn : .none
    }
}
