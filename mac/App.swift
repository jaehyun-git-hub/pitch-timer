import AppKit
import Carbon.HIToolbox

/// 항상 위에 있고, 눌러도 선택되지 않는 창. PPT가 선택된 상태로 남아 리모컨이 계속 동작한다.
final class OverlayPanel: NSPanel {
    init(title: String, clickThrough: Bool) {
        super.init(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        self.title = title
        level = .screenSaver
        // 모든 바탕 화면과 다른 앱의 전체 화면 위에서도 보인다.
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        isOpaque = false; backgroundColor = .clear; hasShadow = false
        hidesOnDeactivate = false; isReleasedWhenClosed = false; animationBehavior = .none
        ignoresMouseEvents = clickThrough; allowsToolTipsWhenApplicationIsInactive = true
    }
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
    override func constrainFrameRect(_ rect: NSRect, to screen: NSScreen?) -> NSRect { rect }
}

final class CoverView: NSView {
    override var isFlipped: Bool { true }
    override func draw(_ dirty: NSRect) { Painter.drawCover(in: bounds.size) }
}

final class TimerView: NSView {
    unowned let app: App
    var scene = Scene()
    init(_ app: App) { self.app = app; super.init(frame: .zero) }
    required init?(coder: NSCoder) { fatalError() }
    override var isFlipped: Bool { true }
    override func draw(_ dirty: NSRect) { Painter.draw(scene, in: bounds.size) }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func mouseDown(with event: NSEvent) { app.press(convert(event.locationInWindow, from: nil), clicks: event.clickCount) }
    override func mouseDragged(with event: NSEvent) { app.dragMoved() }
    override func mouseUp(with event: NSEvent) { app.release(convert(event.locationInWindow, from: nil)) }

    // 화면 읽기(VoiceOver)에서도 시간을 듣고 단추를 누를 수 있게 한다.
    final class Element: NSAccessibilityElement {
        var press: (() -> Void)?
        override func accessibilityPerformPress() -> Bool { press?(); return press != nil }
    }
    override func isAccessibilityElement() -> Bool { true }
    override func accessibilityRole() -> NSAccessibility.Role? { .group }
    private var elements: [String: Element] = [:] // 한 번 만든 것을 계속 써야 읽는 쪽에서 놓치지 않는다.
    override func accessibilityChildren() -> [Any]? {
        func element(_ id: String, _ role: NSAccessibility.Role, _ label: String, _ rect: CGRect) -> Element {
            let e = elements[id] ?? Element(); elements[id] = e
            e.setAccessibilityRole(role); e.setAccessibilityLabel(label); e.setAccessibilityParent(self)
            e.setAccessibilityFrame(window?.convertToScreen(convert(rect, to: nil)) ?? .zero); return e
        }
        let clock = element("clock", .staticText, "남은 시간", CGRect(x: 0, y: 0, width: bounds.width, height: scene.tools ? scene.buttons.first?.rect.minY ?? 0 : bounds.height))
        clock.setAccessibilityValue(scene.clock)
        return [clock] + (scene.tools ? scene.buttons : []).map { b in
            let e = element(b.id, .button, b.tip.isEmpty ? b.text : b.tip, b.rect)
            e.setAccessibilityEnabled(!b.disabled); e.press = b.disabled ? nil : { [unowned self] in app.run(b.id) }
            return e
        }
    }
}

@main
final class App: NSObject, NSApplicationDelegate, NSMenuDelegate {
    static let scales: [CGFloat] = [1, 1.5, 2.2], presets = [3, 5, 7, 10]
    static let hotKeys: [(id: String, letter: String, code: Int)] = [("play", "s", kVK_ANSI_S), ("reset", "r", kVK_ANSI_R), ("full", "f", kVK_ANSI_F), ("show", "t", kVK_ANSI_T)]

    static func main() {
        let app = NSApplication.shared, me = App()
        app.setActivationPolicy(.accessory); app.delegate = me
        withExtendedLifetime(me) { app.run() }
    }

    private var timer = TimerCore()
    private let win = OverlayPanel(title: "발표 타이머", clickThrough: false), cover = OverlayPanel(title: "발표 타이머 테두리", clickThrough: true)
    private var view: TimerView!, tray: NSStatusItem!, ticker: Timer?, awake: NSObjectProtocol?
    private var keysReady = Set<String>()

    /// 창 위쪽 가운데(주 모니터의 왼쪽 위가 0). 접었다 펼 때 시계가 같은 자리에 있게 한다.
    private var anchor = CGPoint.zero
    private var scale: CGFloat = 1, sound = true, full = false, compact = false, hover = false
    private var before = 0.0, alarmAt: Double?, sureUntil = 0.0, movedAt = 0.0, light = 0
    private var hoverId: String?, downId: String?, drawn = "", lastCursor = CGPoint.zero, grab: CGPoint?, dragged = false

    /// 컴퓨터 시계가 바뀌거나 잠자기를 해도 남은 시간이 어긋나지 않는 시계
    private var now: Double { Double(clock_gettime_nsec_np(CLOCK_MONOTONIC)) / 1e6 }

    func applicationDidFinishLaunching(_ note: Notification) {
        view = TimerView(self); win.contentView = view; cover.contentView = CoverView(); cover.alphaValue = 0
        loadPrefs(); before = timer.total
        tray = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        let icon = NSImage(named: "tray"); icon?.isTemplate = true; tray.button?.image = icon; tray.button?.toolTip = "발표 타이머"
        let menu = NSMenu(); menu.autoenablesItems = false; menu.delegate = self; tray.menu = menu
        registerHotKeys()
        NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [unowned self] _ in drawn = ""; tick(); setCover() }
        show()
        let t = Timer(timeInterval: 0.05, repeats: true) { [unowned self] _ in tick() }
        t.tolerance = 0.01; RunLoop.main.add(t, forMode: .common); ticker = t
    }
    /// 이미 떠 있는데 다시 실행하면 숨긴 타이머를 보여 준다.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool { show(); return false }

    // MARK: 설정
    private var prefsFile: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/PitchTimer/prefs.json") }
    private func loadPrefs() {
        let saved = (try? JSONSerialization.jsonObject(with: Data(contentsOf: prefsFile))) as? [String: Any] ?? [:]
        if let total = saved["total"] as? Double { timer.set((total / TimerCore.minute).rounded() * TimerCore.minute) }
        if let on = saved["sound"] as? Bool { sound = on }
        if let s = saved["scale"] as? Double, Self.scales.contains(CGFloat(s)) { scale = CGFloat(s) }
        if let a = saved["anchor"] as? [String: Double], let x = a["cx"], let y = a["top"], abs(x) < 1e6, abs(y) < 1e6 { anchor = CGPoint(x: x, y: y) } else if let main = NSScreen.screens.first { place(on: main) }
    }
    private func savePrefs() {
        // 저장이 안 되어도 타이머는 쓸 수 있다.
        try? FileManager.default.createDirectory(at: prefsFile.deletingLastPathComponent(), withIntermediateDirectories: true)
        let data = try? JSONSerialization.data(withJSONObject: ["total": timer.total, "sound": sound, "scale": Double(scale), "anchor": ["cx": Double(anchor.x), "top": Double(anchor.y)]])
        try? data?.write(to: prefsFile, options: .atomic)
    }

    // MARK: 창 위치
    /// 맥의 화면 좌표(왼쪽 아래가 0)와 anchor 좌표(왼쪽 위가 0)를 서로 바꾼다.
    private func flip(_ r: CGRect) -> CGRect { CGRect(x: r.minX, y: (NSScreen.screens.first?.frame.height ?? 0) - r.maxY, width: r.width, height: r.height) }
    private func screen() -> NSScreen? {
        func distance(_ s: NSScreen) -> CGFloat { let f = flip(s.frame); return hypot(max(f.minX - anchor.x, 0, anchor.x - f.maxX), max(f.minY - anchor.y, 0, anchor.y - f.maxY)) }
        // contains는 오른쪽과 아래쪽 변을 빼고 보므로 맞닿은 모니터 중 하나만 고른다. 모니터 밖이면 가장 가까운 곳.
        return NSScreen.screens.first { flip($0.frame).contains(anchor) } ?? NSScreen.screens.min { distance($0) < distance($1) }
    }
    private func place(on s: NSScreen) { let b = flip(s.visibleFrame); anchor = CGPoint(x: b.maxX - 152 * scale - 24, y: b.minY + 24) }
    private func frame(on s: NSScreen) -> CGRect {
        if full { return s.frame }
        let b = flip(s.frame), size = Painter.size(compact: compact, unit: scale)
        let x = min(max(anchor.x - size.width / 2, b.minX), b.maxX - size.width), y = min(max(anchor.y, b.minY), b.maxY - size.height)
        return flip(CGRect(x: x.rounded(), y: y.rounded(), width: size.width.rounded(), height: size.height.rounded()))
    }

    // MARK: 보이기와 숨기기
    private func show() { drawn = ""; win.orderFrontRegardless(); tick(); setCover() }
    private func toggleShow() { if !win.isVisible { show(); return }; endDrag(); win.orderOut(nil); setCover() }
    private func setFull(_ on: Bool) { endDrag(); full = on; hover = false; show() }
    @objc private func nextScreen() {
        let all = NSScreen.screens; guard let here = screen(), let i = all.firstIndex(of: here) else { return }
        place(on: all[(i + 1) % all.count]); savePrefs(); show()
    }
    private func setCover() {
        // 타이머를 숨겼으면 깜빡이지 않는다.
        guard light > 0, win.isVisible, let s = screen() else { cover.alphaValue = 0; cover.orderOut(nil); return }
        cover.alphaValue = light == 2 ? 1 : 0
        if cover.frame != s.frame { cover.setFrame(s.frame, display: true) }
        // 작은 타이머는 테두리 위에, 전체 화면 타이머는 테두리 아래에 둔다.
        if full { cover.orderFrontRegardless() } else { if !cover.isVisible { cover.orderFrontRegardless() }; win.orderFrontRegardless() }
    }

    // MARK: 메뉴와 단축키
    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        func item(_ title: String, _ id: String, enabled: Bool = true) {
            let i = NSMenuItem(title: title, action: #selector(picked), keyEquivalent: ""); i.target = self; i.representedObject = id; i.isEnabled = enabled
            if keysReady.contains(id), let k = Self.hotKeys.first(where: { $0.id == id }) { i.keyEquivalent = k.letter; i.keyEquivalentModifierMask = [.control, .option] }
            menu.addItem(i)
        }
        item(win.isVisible ? "타이머 숨기기" : "타이머 보이기", "show"); menu.addItem(.separator())
        item(timer.running ? "멈춤" : "시작", "play"); item("처음부터", "reset"); item(full ? "작은 창으로" : "전체 화면", "full")
        item("다른 모니터로 옮기기", "next", enabled: NSScreen.screens.count > 1); menu.addItem(.separator()); item("종료", "exit")
    }
    @objc private func picked(_ item: NSMenuItem) { if let id = item.representedObject as? String { command(id) } }
    private func command(_ id: String) {
        switch id { case "show": toggleShow(); case "next": nextScreen(); case "exit": NSApp.terminate(nil); default: run(id) }
    }
    private func registerHotKeys() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, event, me in
            var key = EventHotKeyID()
            guard let me, GetEventParameter(event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size, nil, &key) == noErr else { return noErr }
            Unmanaged<App>.fromOpaque(me).takeUnretainedValue().command(App.hotKeys[Int(key.id)].id); return noErr
        }, 1, &spec, Unmanaged.passUnretained(self).toOpaque(), nil)
        for (i, k) in Self.hotKeys.enumerated() {
            var ref: EventHotKeyRef?
            if RegisterEventHotKey(UInt32(k.code), UInt32(controlKey | optionKey), EventHotKeyID(signature: 0x5054_4d52, id: UInt32(i)), GetApplicationEventTarget(), 0, &ref) == noErr { keysReady.insert(k.id) }
        }
    }

    // MARK: 타이머 안의 단추
    func run(_ id: String) {
        let now = now
        switch id {
        case "play": timer.toggle(now); keepAwake()
        case "reset": timer.reset(); before = timer.total; keepAwake()
        case "minus", "plus": timer.add(id == "plus" ? TimerCore.minute : -TimerCore.minute, now); before = timer.remaining(now); savePrefs()
        case "sound": sound.toggle(); savePrefs(); if sound { Bell.ring(1) }
        case "size": scale = Self.scales[(Self.scales.firstIndex(of: scale)! + 1) % Self.scales.count]; savePrefs()
        case "full": setFull(!full); return
        // 진행 중에 잘못 눌러 시간이 사라지지 않도록 한 번 더 확인한다.
        case "quit": if !timer.running || now < sureUntil { NSApp.terminate(nil); return }; sureUntil = now + 2500
        default: if let min = Int(id) { timer.set(Double(min) * TimerCore.minute); before = timer.total; savePrefs(); keepAwake() }
        }
        tick()
    }
    /// 진행 중에는 맥이 이 앱을 느리게 돌리지 못하게 한다. 화면 보호기나 잠자기 설정은 바꾸지 않는다.
    private func keepAwake() {
        if timer.running, awake == nil { awake = ProcessInfo.processInfo.beginActivity(options: .userInitiatedAllowingIdleSystemSleep, reason: "발표 타이머 진행 중") }
        else if !timer.running, let a = awake { ProcessInfo.processInfo.endActivity(a); awake = nil }
    }

    // MARK: 화면 갱신
    private func tick() {
        let now = now, left = timer.remaining(now), cue = TimerCore.cue(before, left, timer.total)
        before = left
        if cue == .warn, sound { Bell.ring(1) }
        if cue == .end { if sound { Bell.ring(3) }; alarmAt = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? nil : now }
        if left > 0 { alarmAt = nil }
        let next = timer.running ? TimerCore.flash(left) : 0
        if next != light { light = next; setCover() }
        guard win.isVisible else { return }

        let cursor = NSEvent.mouseLocation
        if cursor != lastCursor { lastCursor = cursor; movedAt = now }
        if grab == nil { hover = NSMouseInRect(cursor, win.frame, false) && (!full || now - movedAt < 2500) }
        // 진행 중에 마우스를 치우면 시계만 남긴다. 끄는 동안에는 창 크기를 바꾸지 않는다.
        let quiet = timer.running && !hover && grab == nil
        if grab == nil { compact = quiet && !full }
        render(now, left, quiet)
        let over = hover && grab == nil ? hit(CGPoint(x: cursor.x - win.frame.minX, y: win.frame.maxY - cursor.y)) : nil
        if over != hoverId { hoverId = over; render(now, left, quiet) }
    }

    private func render(_ now: Double, _ left: Double, _ quiet: Bool) {
        guard let s = screen() else { return }
        let frame = grab == nil ? frame(on: s) : win.frame, u = full ? 1 : scale, locked = timer.running && left > 0, sure = timer.running && now < sureUntil
        var v = Scene(clock: TimerCore.format(left), phase: TimerCore.phase(left, timer.total), red: light == 2 && !full, full: full, compact: compact, tools: grab == nil ? !quiet : view.scene.tools, muted: !sound, unit: u)
        v.dim = alarmAt.map { now - $0 < 3000 && Int((now - $0) / 250) % 2 == 1 } ?? false
        v.progress = min(1, max(0, left / timer.total)); v.hover = hoverId; v.down = downId
        let play = timer.running ? "멈춤" : timer.fresh ? "시작" : "이어서"
        // 바뀐 것이 없으면 다시 그리지 않는다.
        let state = "\(v.clock)|\(v.phase)|\(v.red)|\(v.dim)|\(full)|\(compact)|\(quiet)|\(sound)|\(u)|\(frame)|\(Int(v.progress * frame.width * 2))|\(hoverId ?? "")|\(downId ?? "")|\(locked)|\(sure)|\(play)|\(timer.total)"
        if state == drawn { return }
        drawn = state

        // 진행 중에 시간 단추를 잘못 눌러 처음으로 돌아가지 않게 막는다. 시간이 끝난 뒤에는 다음 발표를 바로 고를 수 있다.
        var presets = Self.presets.map { Button(id: "\($0)", text: "\($0)분", pressed: timer.total == Double($0) * TimerCore.minute, disabled: locked, flex: 1) }
        presets.append(Button(id: "minus", text: "−1", tip: "1분 줄이기", look: .outline, flex: 0.8)); presets.append(Button(id: "plus", text: "+1", tip: "1분 늘리기", look: .outline, flex: 0.8))
        var actions = [Button(id: "play", text: play, look: .main, flex: 1.25), Button(id: "reset", text: "처음부터", flex: 1.75), Button(id: "sound", tip: sound ? "소리 끄기" : "소리 켜기", look: .icon, width: 36 * u)]
        if !full { actions.append(Button(id: "size", tip: "창 크기 바꾸기", look: .icon, width: 36 * u)) }
        actions.append(Button(id: "full", tip: full ? "작은 창으로" : "전체 화면", look: .icon, width: 36 * u))
        actions.append(sure ? Button(id: "quit", text: "끝내기", look: .main, width: Painter.width("끝내기", Painter.textFont((full ? 16 : 13.1) * u)) + 12 * u) : Button(id: "quit", tip: "끝내기", look: .icon, width: 36 * u))
        v.buttons = Painter.place(presets, actions, in: frame.size, full: full, unit: u)

        let tips = v.tools ? v.buttons.filter { !$0.tip.isEmpty } : [], old = view.scene.tools ? view.scene.buttons.filter { !$0.tip.isEmpty } : []
        view.scene = v; view.needsDisplay = true
        if win.frame != frame { win.setFrame(frame, display: true) }
        if tips.map(\.tip) != old.map(\.tip) || tips.map(\.rect) != old.map(\.rect) || drawn.isEmpty { view.removeAllToolTips(); for b in tips { view.addToolTip(b.rect, owner: b.tip as NSString, userData: nil) } }
    }

    // MARK: 마우스
    private func hit(_ p: CGPoint) -> String? { view.scene.tools ? view.scene.buttons.first { $0.rect.contains(p) && !$0.disabled }?.id : nil }
    /// 끌거나 두 번 눌러 전체 화면으로 바꿀 수 있는 곳: 단추 두 줄의 위쪽 전체
    private func onClock(_ p: CGPoint) -> Bool { !view.scene.tools || p.y < (view.scene.buttons.first?.rect.minY ?? 0) - 6 * view.scene.unit }

    func press(_ p: CGPoint, clicks: Int) {
        movedAt = now; downId = hit(p)
        if downId == nil, onClock(p) {
            if clicks == 2 { setFull(!full); return }
            if !full { let c = NSEvent.mouseLocation; grab = CGPoint(x: c.x - win.frame.minX, y: c.y - win.frame.minY); dragged = false }
        }
        tick()
    }
    func dragMoved() {
        guard let g = grab else { return }
        let c = NSEvent.mouseLocation, to = CGPoint(x: c.x - g.x, y: c.y - g.y)
        if to == win.frame.origin { return }
        // 끄는 동안에도 자리를 고쳐 두어 테두리가 옮겨 간 모니터에서 깜빡인다.
        win.setFrameOrigin(to); let f = flip(win.frame); anchor = CGPoint(x: f.midX, y: f.minY); dragged = true
    }
    func release(_ p: CGPoint) {
        if grab != nil { dragMoved(); endDrag(); tick(); return }
        let id = downId; downId = nil
        if let id, id == hit(p) { run(id) } else { tick() }
    }
    private func endDrag() {
        downId = nil
        if grab == nil { return }
        grab = nil; if dragged { savePrefs() }
        drawn = ""; setCover() // 다른 모니터로 옮겼으면 테두리도 따라간다.
    }
}
