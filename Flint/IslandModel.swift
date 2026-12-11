import Combine
import SwiftUI

@MainActor
final class IslandModel: ObservableObject {
    enum Tab: Hashable {
        case media, shelf, sound, devices, timer, recording
    }

    static let compactWing: CGFloat = 38
    static let recordingWing: CGFloat = 66
    static let expandedWidth: CGFloat = 600
    static let expandedContentHeight: CGFloat = 124

    @Published var notchSize = CGSize(width: 0, height: 24)
    @Published var hasNotch = false
    @Published var tab = Tab.media
    @Published var isDropTargeted = false
    @Published private(set) var isExpanded = false
    @Published private(set) var isWelcoming = false
    /// Set when files are dropped on the notch, so it stays open until closed by hand.
    @Published private(set) var isPinned = false

    let nowPlaying: NowPlaying
    let ember: EmberLink
    let shelf: Shelf
    let lyrics: Lyrics
    let devices: DeviceWatcher
    let weather: Weather
    let batteries = Devices()
    let audio = AudioRouter()
    let countdown = Countdown()
    private var countdownObserver: AnyCancellable?

    init(nowPlaying: NowPlaying, ember: EmberLink, shelf: Shelf, lyrics: Lyrics, devices: DeviceWatcher, weather: Weather) {
        self.nowPlaying = nowPlaying
        self.ember = ember
        self.shelf = shelf
        self.lyrics = lyrics
        self.devices = devices
        self.weather = weather
        countdownObserver = countdown.objectWillChange.sink { [weak self] _ in
            MainActor.assumeIsolated { self?.objectWillChange.send() }
        }
    }

    /// Charging and headphone notes briefly take over the closed island.
    var alert: IslandAlert? {
        guard UserDefaults.standard.bool(forKey: SettingsKey.showsAlerts, default: true) else { return nil }
        return devices.alert
    }

    /// A recording takes the island over from music until it stops.
    var showsRecording: Bool {
        ember.isActive
    }

    private var showsMedia: Bool {
        UserDefaults.standard.bool(forKey: SettingsKey.showsMedia, default: true)
    }

    private var showsEmber: Bool {
        UserDefaults.standard.bool(forKey: SettingsKey.showsEmber, default: true)
    }

    var showsClipSaved: Bool {
        !showsRecording && ember.justSavedClip
    }

    /// Clipping sits above music, since it usually means a game is running full screen.
    var showsClipping: Bool {
        showsEmber && !showsRecording && !showsClipSaved && ember.isClipping
    }

    /// A running timer sits above clipping and music, since it was started on purpose.
    var showsTimer: Bool {
        !showsRecording && !showsClipSaved && countdown.isActive
    }

    private var usesWideWings: Bool {
        alert != nil || showsRecording || showsClipSaved || showsTimer || showsClipping
    }

    var showsCompact: Bool {
        usesWideWings || (showsMedia && nowPlaying.isPlaying && nowPlaying.track != nil)
    }

    var tabs: [Tab] {
        if showsRecording { return [.recording, .media, .shelf, .sound, .devices, .timer] }
        return ember.isRunning ? [.media, .shelf, .sound, .devices, .timer, .recording] : [.media, .shelf, .sound, .devices, .timer]
    }

    var topRadius: CGFloat {
        isExpanded ? 14 : 6
    }

    var bottomRadius: CGFloat {
        if isExpanded { return 30 }
        return hasNotch ? 10 : notchSize.height / 2
    }

    /// The space the hardware notch takes up between the left and right halves of the compact pill.
    var gap: CGFloat {
        hasNotch ? notchSize.width : 28
    }

    var headerHeight: CGFloat {
        hasNotch ? notchSize.height : 30
    }

    /// The open island's inner size, fixed whatever the island is doing, so its
    /// content never gets squeezed while the island folds away around it.
    var expandedContentSize: CGSize {
        CGSize(width: max(Self.expandedWidth, notchSize.width + 220), height: headerHeight + Self.expandedContentHeight + 14)
    }

    var compactContentSize: CGSize {
        let wing = usesWideWings ? Self.recordingWing : Self.compactWing
        return CGSize(width: gap + wing * 2, height: notchSize.height)
    }

    var size: CGSize {
        if isExpanded {
            let inner = expandedContentSize
            return CGSize(width: inner.width + topRadius * 2, height: inner.height)
        }
        if showsCompact {
            let inner = compactContentSize
            return CGSize(width: inner.width + topRadius * 2, height: inner.height)
        }
        return hasNotch ? CGSize(width: notchSize.width + topRadius * 2, height: notchSize.height) : .zero
    }

    func welcome() {
        NSHapticFeedbackManager.defaultPerformer.perform(.generic, performanceTime: .now)
        isWelcoming = true
        isExpanded = true
    }

    func finishWelcome() {
        UserDefaults.standard.set(true, forKey: SettingsKey.hasWelcomed)
        isWelcoming = false
        isExpanded = false
    }

    func setExpanded(_ expanded: Bool, for preferred: Tab? = nil) {
        guard !isWelcoming else { return }
        if let preferred { tab = preferred }
        if !tabs.contains(tab) { tab = .media }
        guard expanded != isExpanded, expanded || !isPinned else { return }
        if expanded {
            nowPlaying.refreshPosition()
            NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now)
        } else {
            isDropTargeted = false
        }
        isExpanded = expanded
    }

    func pin() {
        isPinned = true
        tab = .shelf
        isExpanded = true
    }

    func close() {
        isPinned = false
        isDropTargeted = false
        isExpanded = false
    }
}
