import AppKit
import SwiftUI

/// A countdown timer that lives in the notch. While it runs, the time left sits beside
/// the camera, so it stays visible above every other window.
@MainActor
final class Countdown: ObservableObject {
    enum State: Equatable {
        case idle
        case running(end: Date)
        case paused(remaining: TimeInterval)
        case finished
    }

    static let presets: [TimeInterval] = [60, 300, 600, 900, 1500, 3600]
    static let longest: TimeInterval = 24 * 3600 - 1

    @Published private(set) var state = State.idle
    @Published private(set) var total: TimeInterval = 0
    @Published var chosen: TimeInterval {
        didSet { UserDefaults.standard.set(chosen, forKey: SettingsKey.timerLength) }
    }

    private var alarm: Task<Void, Never>?
    private var sound: NSSound?

    init() {
        let saved = UserDefaults.standard.double(forKey: SettingsKey.timerLength)
        chosen = saved > 0 ? saved : 300
    }

    var isActive: Bool {
        state != .idle
    }

    var isPaused: Bool {
        if case .paused = state { return true }
        return false
    }

    func remaining(at date: Date) -> TimeInterval {
        switch state {
        case .idle: chosen
        case .running(let end): max(end.timeIntervalSince(date), 0)
        case .paused(let remaining): remaining
        case .finished: 0
        }
    }

    func progress(at date: Date) -> Double {
        guard total > 0 else { return 0 }
        return 1 - remaining(at: date) / total
    }

    func adjustChosen(by seconds: TimeInterval) {
        chosen = min(max(chosen + seconds, 10), Self.longest)
    }

    func start(_ length: TimeInterval? = nil) {
        if let length { chosen = length }
        total = chosen
        run(for: chosen)
    }

    func togglePause() {
        switch state {
        case .running(let end):
            alarm?.cancel()
            state = .paused(remaining: max(end.timeIntervalSinceNow, 0))
        case .paused(let remaining):
            run(for: remaining)
        default:
            break
        }
    }

    func addMinute() {
        switch state {
        case .running(let end):
            total += 60
            run(for: end.timeIntervalSinceNow + 60)
        case .paused(let remaining):
            total += 60
            state = .paused(remaining: remaining + 60)
        case .finished:
            stopSound()
            total = 60
            run(for: 60)
        case .idle:
            break
        }
    }

    func cancel() {
        alarm?.cancel()
        stopSound()
        state = .idle
    }

    private func run(for seconds: TimeInterval) {
        alarm?.cancel()
        state = .running(end: Date().addingTimeInterval(seconds))
        alarm = Task { [weak self] in
            try? await Task.sleep(for: .seconds(seconds))
            guard !Task.isCancelled else { return }
            self?.finish()
        }
    }

    private func finish() {
        state = .finished
        NSHapticFeedbackManager.defaultPerformer.perform(.levelChange, performanceTime: .now)
        let sound = NSSound(named: "Glass")
        sound?.loops = true
        sound?.play()
        self.sound = sound

        // The chime repeats for a short while, then the notch stays on "Done" until dismissed.
        alarm = Task { [weak self] in
            try? await Task.sleep(for: .seconds(8))
            guard !Task.isCancelled else { return }
            self?.stopSound()
        }
    }

    private func stopSound() {
        sound?.stop()
        sound = nil
    }

    static func format(_ seconds: TimeInterval) -> String {
        let total = Int(seconds.rounded(.up))
        if total >= 3600 {
            return String(format: "%d:%02d:%02d", total / 3600, total / 60 % 60, total % 60)
        }
        return String(format: "%d:%02d", total / 60, total % 60)
    }

    static func label(for preset: TimeInterval) -> String {
        preset >= 3600 ? "\(Int(preset) / 3600) hr" : "\(Int(preset) / 60) min"
    }
}

struct CompactTimerView: View {
    @ObservedObject var countdown: Countdown
    let gap: CGFloat
    let height: CGFloat

    var body: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { context in
            let isPaused = countdown.isPaused
            let isFinished = countdown.state == .finished
            let blink = Int(context.date.timeIntervalSinceReferenceDate * 2).isMultiple(of: 2)

            HStack(spacing: 0) {
                ZStack {
                    Circle().stroke(.white.opacity(0.18), lineWidth: 2)
                    Circle()
                        .trim(from: 0, to: 1 - countdown.progress(at: context.date))
                        .stroke(isPaused ? Color.orange : Color.yellow, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                    if isFinished {
                        Image(systemName: "bell.fill")
                            .font(.system(size: 8, weight: .bold))
                            .foregroundStyle(.yellow)
                    }
                }
                .frame(width: 14, height: 14)
                .frame(width: IslandModel.recordingWing, alignment: .center)

                Spacer(minLength: gap)

                Text(isFinished ? "Done" : Countdown.format(countdown.remaining(at: context.date)))
                    .font(.system(size: 12, weight: .semibold).monospacedDigit())
                    .foregroundStyle(isPaused ? .white.opacity(0.55) : .white)
                    .opacity(isFinished && !blink ? 0.35 : 1)
                    .frame(width: IslandModel.recordingWing, alignment: .center)
            }
            .frame(height: height)
        }
    }
}

struct TimerPanelView: View {
    @ObservedObject var countdown: Countdown

    var body: some View {
        if countdown.isActive {
            activePanel
        } else {
            setupPanel
        }
    }

    private var setupPanel: some View {
        HStack(spacing: 16) {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 6) {
                    stepButton("minus", help: "One minute less") { countdown.adjustChosen(by: -60) }
                    Text(Countdown.format(countdown.chosen))
                        .font(.system(size: 30, weight: .semibold).monospacedDigit())
                        .foregroundStyle(.ink)
                        .contentTransition(.numericText())
                        .frame(minWidth: 110)
                    stepButton("plus", help: "One minute more") { countdown.adjustChosen(by: 60) }
                }
                HStack(spacing: 6) {
                    ForEach(Countdown.presets, id: \.self) { preset in
                        Button {
                            withAnimation(.easeOut(duration: 0.15)) { countdown.chosen = preset }
                        } label: {
                            Text(Countdown.label(for: preset))
                                .font(.system(size: 11, weight: .medium))
                                .foregroundStyle(.ink.opacity(countdown.chosen == preset ? 1 : 0.7))
                                .padding(.horizontal, 9)
                                .padding(.vertical, 5)
                                .background(.white.opacity(countdown.chosen == preset ? 0.2 : 0.08), in: Capsule())
                                .contentShape(Capsule())
                        }
                        .buttonStyle(PressScaleStyle())
                    }
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)

            RoundControl(symbol: "play.fill", fill: .orange, help: "Start timer") {
                countdown.start()
            }
        }
        .frame(maxHeight: .infinity)
    }

    private var activePanel: some View {
        TimelineView(.periodic(from: .now, by: 0.5)) { context in
            let isFinished = countdown.state == .finished
            let isPaused = countdown.isPaused

            HStack(spacing: 16) {
                ZStack {
                    Circle().stroke(.ink.opacity(0.14), lineWidth: 5)
                    Circle()
                        .trim(from: 0, to: 1 - countdown.progress(at: context.date))
                        .stroke(isPaused ? Color.orange : Color.yellow, style: StrokeStyle(lineWidth: 5, lineCap: .round))
                        .rotationEffect(.degrees(-90))
                    Image(systemName: isFinished ? "bell.fill" : "timer")
                        .font(.system(size: 18, weight: .semibold))
                        .foregroundStyle(.ink)
                }
                .padding(3)
                .frame(width: 62, height: 62)

                VStack(alignment: .leading, spacing: 4) {
                    Text(isFinished ? "Time's up" : isPaused ? "Paused" : "Timer")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(.ink.opacity(0.6))
                    Text(Countdown.format(countdown.remaining(at: context.date)))
                        .font(.system(size: 30, weight: .semibold).monospacedDigit())
                        .foregroundStyle(.ink)
                        .contentTransition(.numericText())
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                RoundControl(symbol: "plus", fill: .white.opacity(0.14), help: "Add one minute") {
                    countdown.addMinute()
                }
                if !isFinished {
                    RoundControl(symbol: isPaused ? "play.fill" : "pause.fill", fill: .white.opacity(0.14), help: isPaused ? "Resume" : "Pause") {
                        countdown.togglePause()
                    }
                }
                RoundControl(symbol: isFinished ? "checkmark" : "xmark", fill: isFinished ? .green : .red, help: isFinished ? "Dismiss" : "Cancel timer") {
                    countdown.cancel()
                }
            }
            .frame(maxHeight: .infinity)
        }
    }

    private func stepButton(_ symbol: String, help: String, action: @escaping @MainActor () -> Void) -> some View {
        Button {
            withAnimation(.easeOut(duration: 0.15)) { action() }
        } label: {
            Image(systemName: symbol)
                .font(.system(size: 11, weight: .bold))
                .foregroundStyle(.ink)
                .frame(width: 24, height: 24)
                .background(.white.opacity(0.1), in: Circle())
                .contentShape(Circle())
        }
        .buttonStyle(PressScaleStyle())
        .help(help)
    }
}
