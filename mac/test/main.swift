import Foundation

// ../../windows/test/Test.cs와 같은 항목을 확인한다. 하나라도 틀리면 0이 아닌 값으로 끝난다.
let M = TimerCore.minute
var failed = 0
func equal<T: Equatable>(_ actual: T, _ expected: T, _ what: String) {
    if actual == expected { return }
    failed += 1; print("틀림: \(what) — 나온 값 \(actual), 맞는 값 \(expected)")
}

var t = TimerCore()
t.start(1000); equal(t.remaining(61_000), 4 * M, "시작")
t.pause(61_000); equal(t.remaining(999_000), 4 * M, "멈춤")
t.start(200_000); equal(t.remaining(260_000), 3 * M, "이어서")
t.reset(); equal(t.running, false, "처음부터"); equal(t.remaining(0), 5 * M, "처음부터")

t = TimerCore()
t.add(M, 0); equal(t.total, 6 * M, "시작 전에는 발표 시간을 바꾼다")
t.start(0); t.add(M, 0); equal(t.remaining(0), 7 * M, "진행 중에는 남은 시간"); equal(t.total, 6 * M, "진행 중에는 발표 시간 그대로")
t.reset(); equal(t.remaining(0), 6 * M, "되돌리면 발표 시간")

t = TimerCore(total: M)
t.add(-M, 0); equal(t.total, M, "최소 1분")
t.start(0); t.add(-M, 30_000); equal(t.remaining(30_000), 30_000, "남은 시간보다 많이 줄이지 않는다")
t = TimerCore(total: TimerCore.longest); t.add(M, 0); equal(t.total, TimerCore.longest, "최대 180분")

for (ms, text) in [(5 * M, "5:00"), (59_001, "1:00"), (9_500, "0:10"), (0, "0:00"), (-500, "0:00"), (-999, "0:00"), (-1000, "+0:01"), (-72_400, "+1:12"), (180 * M, "180:00")] { equal(TimerCore.format(ms), text, "시간 표시") }

equal(TimerCore.phase(61_000, 5 * M), .normal, "색"); equal(TimerCore.phase(60_000, 5 * M), .warn, "색"); equal(TimerCore.phase(0, 5 * M), .over, "색")
equal(TimerCore.phase(60_000, M), .normal, "1분 색"); equal(TimerCore.phase(10_000, M), .warn, "1분 색")

equal(TimerCore.cue(60_100, 59_900, 5 * M), .warn, "1분 전 알림"); equal(TimerCore.cue(59_900, 59_700, 5 * M), .none, "알림은 한 번")
equal(TimerCore.cue(100, -100, 5 * M), .end, "끝 알림"); equal(TimerCore.cue(-100, -300, 5 * M), .none, "끝 알림은 한 번")
equal(TimerCore.cue(90_000, -5_000, 5 * M), .end, "건너뛰어도 끝 알림")

for (ms, light) in [(10_100.0, 0), (10_000, 2), (9_500, 1), (9_000, 2), (200, 1), (0, 0), (-700, 0)] { equal(TimerCore.flash(ms), light, "깜빡임 \(ms)") }
var on = 0, was = 0
for ms in stride(from: 10_500.0, to: -500, by: -50) { let v = TimerCore.flash(ms); if v == 2 && was != 2 { on += 1 }; was = v }
equal(on, 10, "깜빡이는 횟수")

print(failed == 0 ? "모두 통과" : "\(failed)건 틀림")
exit(Int32(failed))
