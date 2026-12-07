using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Flint.Core;
using Flint.Ember;
using Flint.Media;

namespace Flint;

public partial class IslandWindow : Window
{
    private enum CompactKind
    {
        Idle,
        Media,
        Recording,
        ClipSaved,
        Clipping
    }

    private enum Tab
    {
        Media,
        Ember
    }

    private const double ExpandedWidth = 540;
    private const double ExpandedHeight = 200;
    private const double CompactHeight = 34;
    private const double TaskbarGap = 8;

    private static readonly Duration MorphDuration = new(TimeSpan.FromMilliseconds(280));
    private static readonly IEasingFunction MorphEase = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly MediaWatcher _media;
    private readonly EmberBridge _ember;
    private readonly DispatcherTimer _tickTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _watchTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    private readonly Random _random = new();

    private IntPtr _handle;
    private string _screenDevice = "";
    private bool _isExpanded;
    private bool _hiddenForFullscreen;
    private bool _isScrubbing;
    private bool _isPositioning;
    private Tab _tab = Tab.Media;
    private Tab? _pinnedTab;
    private Size _targetSize = new(110, 30);

    public IslandWindow(MediaWatcher media, EmberBridge ember)
    {
        _media = media;
        _ember = ember;
        InitializeComponent();

        _media.Changed += Refresh;
        _ember.Changed += OnEmberChanged;
        AppSettings.Changed += OnSettingsChanged;

        _tickTimer.Tick += (_, _) => Tick();
        _watchTimer.Tick += (_, _) => Watch();
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (!island.IsMouseOver && !_isScrubbing)
                SetExpanded(false);
        };

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Background);
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.BeginInvoke(Reposition);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLongPtr(_handle, NativeMethods.GwlExStyle).ToInt64();
        style |= NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate | NativeMethods.WsExTopmost;
        NativeMethods.SetWindowLongPtr(_handle, NativeMethods.GwlExStyle, new IntPtr(style));

        ApplyPlacementStyle();
        Reposition();
        Refresh();
        _tickTimer.Start();
        _watchTimer.Start();
    }

    private void OnSettingsChanged()
    {
        ApplyPlacementStyle();
        Reposition();
        Refresh();
    }

    private void OnEmberChanged()
    {
        if (_ember.IsRecording && !_isExpanded)
            _tab = Tab.Ember;
        Refresh();
    }

    private bool IsAtTop => AppSettings.Current.Placement == IslandPlacement.TopCentre;

    private bool EmberAvailable => AppSettings.Current.ShowEmber && _ember.IsConnected;

    private void ApplyPlacementStyle()
    {
        island.VerticalAlignment = IsAtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        expandedView.VerticalAlignment = IsAtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        UpdateCorners(_targetSize.Height);
    }

    private void UpdateCorners(double height)
    {
        var radius = _isExpanded ? 24 : Math.Min(height / 2, 17);
        island.CornerRadius = IsAtTop ? new CornerRadius(0, 0, radius, radius) : new CornerRadius(radius);
    }

    /// Positions the window in physical pixels, since WPF's DIPs don't map cleanly across mixed-DPI monitors.
    private void Reposition()
    {
        if (_handle == IntPtr.Zero || _isPositioning)
            return;
        _isPositioning = true;
        try
        {
            var screen = ScreenPlacement.Resolve(AppSettings.Current);
            _screenDevice = screen.DeviceName;
            var bounds = screen.Bounds;
            var scale = NativeMethods.ScaleForMonitorAt(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            var width = (int)Math.Round(Width * scale);
            var height = (int)Math.Round(Height * scale);
            var x = bounds.Left + (bounds.Width - width) / 2;
            var y = IsAtTop
                ? bounds.Top
                : screen.WorkingArea.Bottom - height - (int)Math.Round(TaskbarGap * scale);
            NativeMethods.SetWindowPos(_handle, NativeMethods.HwndTopmost, x, y, width, height, NativeMethods.SwpNoActivate);
        }
        finally
        {
            _isPositioning = false;
        }
    }

    private void Watch()
    {
        var settings = AppSettings.Current;
        if (settings.Monitor == MonitorChoice.FollowMouse && !_isExpanded &&
            ScreenPlacement.Resolve(settings).DeviceName != _screenDevice)
            Reposition();

        var hide = false;
        if (settings.HideInFullscreen && _handle != IntPtr.Zero)
        {
            var monitor = NativeMethods.MonitorFromWindow(_handle, NativeMethods.MonitorDefaultToNearest);
            hide = FullscreenWatcher.IsFullscreenOn(monitor, _handle);
        }
        if (hide != _hiddenForFullscreen)
        {
            _hiddenForFullscreen = hide;
            Refresh();
        }
        else if (!hide)
        {
            // Other topmost windows can sneak above the island; this puts it back without stealing focus.
            NativeMethods.SetWindowPos(_handle, NativeMethods.HwndTopmost, 0, 0, 0, 0,
                NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize | 0x0002);
        }
    }

    private CompactKind CurrentKind()
    {
        if (EmberAvailable && _ember.IsRecording) return CompactKind.Recording;
        if (EmberAvailable && _ember.JustSavedClip) return CompactKind.ClipSaved;
        if (EmberAvailable && _ember.IsClipping && !(_media.IsPlaying && _media.HasTrack)) return CompactKind.Clipping;
        if (_media.HasTrack && _media.IsPlaying) return CompactKind.Media;
        if (EmberAvailable && _ember.IsClipping) return CompactKind.Clipping;
        return CompactKind.Idle;
    }

    private void Refresh()
    {
        var kind = CurrentKind();
        var hiddenWhenIdle = AppSettings.Current.OnlyWhenActive && kind == CompactKind.Idle && !_isExpanded;
        island.Visibility = _hiddenForFullscreen || hiddenWhenIdle ? Visibility.Hidden : Visibility.Visible;
        if (island.Visibility != Visibility.Visible && _isExpanded)
            SetExpanded(false);

        if (!EmberAvailable)
            _tab = Tab.Media;
        else if (_pinnedTab is { } pinned)
            _tab = pinned;

        RenderCompact(kind);
        RenderMedia();
        RenderEmber();
        RenderTabs();
        Morph(kind);
    }

    private void RenderCompact(CompactKind kind)
    {
        compactArtFrame.Visibility = kind == CompactKind.Media ? Visibility.Visible : Visibility.Collapsed;
        compactDot.Visibility = kind is CompactKind.Recording or CompactKind.Clipping or CompactKind.ClipSaved
            ? Visibility.Visible : Visibility.Collapsed;
        waveform.Visibility = kind == CompactKind.Media ? Visibility.Visible : Visibility.Collapsed;
        compactTrailing.Visibility = kind is CompactKind.Recording or CompactKind.Clipping ? Visibility.Visible : Visibility.Collapsed;
        compactText.HorizontalAlignment = kind == CompactKind.Idle ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        compactText.Foreground = (Brush)FindResource("PrimaryTextBrush");

        switch (kind)
        {
            case CompactKind.Media:
                compactArtFrame.Background = _media.Artwork != null
                    ? new ImageBrush(_media.Artwork) { Stretch = Stretch.UniformToFill }
                    : (Brush)FindResource("SurfaceBrush");
                compactText.Text = string.IsNullOrEmpty(_media.Artist) ? _media.Title : $"{_media.Title}  ·  {_media.Artist}";
                break;
            case CompactKind.Recording:
                compactDot.Fill = (Brush)FindResource("RecordBrush");
                compactText.Text = _ember.State == RecordingState.Paused ? "Paused" : "Recording";
                break;
            case CompactKind.Clipping:
                compactDot.Fill = (Brush)FindResource("ClipBrush");
                compactText.Text = "Clipping";
                break;
            case CompactKind.ClipSaved:
                compactDot.Fill = (Brush)FindResource("SavedBrush");
                compactText.Text = "Clip saved";
                break;
            default:
                compactText.Text = AppSettings.Current.ShowClock ? DateTime.Now.ToString("HH:mm") : "";
                compactText.Foreground = (Brush)FindResource("SecondaryTextBrush");
                break;
        }
    }

    private void RenderMedia()
    {
        var hasTrack = _media.HasTrack;
        titleText.Text = hasTrack ? _media.Title : "Nothing playing";
        artistText.Text = hasTrack ? _media.Artist : "Play something in Spotify, a browser or any app with media controls.";
        artistText.TextWrapping = hasTrack ? TextWrapping.NoWrap : TextWrapping.Wrap;
        sourceText.Text = hasTrack ? _media.Source : "";
        expandedArt.ImageSource = _media.Artwork;
        artPlaceholder.Visibility = _media.Artwork == null ? Visibility.Visible : Visibility.Collapsed;
        playButton.Content = _media.IsPlaying ? "" : "";
        playButton.IsEnabled = previousButton.IsEnabled = nextButton.IsEnabled = hasTrack;
        timelineRow.Visibility = hasTrack && _media.Duration > TimeSpan.Zero ? Visibility.Visible : Visibility.Hidden;
        scrubber.Cursor = _media.CanSeek ? Cursors.Hand : Cursors.Arrow;
        UpdateTimeline();
    }

    private void RenderEmber()
    {
        var recording = _ember.IsRecording;
        if (recording)
        {
            var paused = _ember.State == RecordingState.Paused;
            emberDot.Fill = (Brush)FindResource(paused ? "SecondaryTextBrush" : "RecordBrush");
            emberStatus.Text = paused ? "Recording paused" : "Recording";
            emberHint.Text = "Ember is recording your screen.";
            pauseButton.Content = paused ? "Resume" : "Pause";
        }
        else if (_ember.IsClipping)
        {
            emberDot.Fill = (Brush)FindResource("ClipBrush");
            emberStatus.Text = _ember.JustSavedClip ? "Clip saved" : "Clipping";
            emberHint.Text = "Ember is keeping the last few minutes. Save a clip to keep them.";
        }
        else
        {
            emberDot.Fill = (Brush)FindResource("TertiaryTextBrush");
            emberStatus.Text = _ember.JustSavedClip ? "Clip saved" : "Ready";
            emberHint.Text = "Start clipping to keep a rolling buffer you can save at any time.";
        }

        pauseButton.Visibility = stopButton.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        clipButton.IsEnabled = recording || _ember.IsClipping;
        clippingButton.Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
        clippingButton.Content = _ember.IsClipping ? "Stop clipping" : "Start clipping";
        UpdateEmberTimers();
    }

    private void RenderTabs()
    {
        emberTab.Visibility = EmberAvailable ? Visibility.Visible : Visibility.Collapsed;
        mediaTab.Foreground = (Brush)FindResource(_tab == Tab.Media ? "PrimaryTextBrush" : "TertiaryTextBrush");
        emberTab.Foreground = (Brush)FindResource(_tab == Tab.Ember ? "PrimaryTextBrush" : "TertiaryTextBrush");
        mediaPanel.Visibility = _tab == Tab.Media ? Visibility.Visible : Visibility.Collapsed;
        emberPanel.Visibility = _tab == Tab.Ember ? Visibility.Visible : Visibility.Collapsed;
    }

    private Size CompactSize(CompactKind kind) => kind switch
    {
        CompactKind.Media => new Size(320, CompactHeight),
        CompactKind.Recording or CompactKind.Clipping => new Size(220, CompactHeight),
        CompactKind.ClipSaved => new Size(160, CompactHeight),
        _ => AppSettings.Current.ShowClock ? new Size(110, 30) : new Size(84, 10)
    };

    private void Morph(CompactKind kind)
    {
        var target = _isExpanded ? new Size(ExpandedWidth, ExpandedHeight) : CompactSize(kind);
        if (target == _targetSize)
            return;
        _targetSize = target;
        UpdateCorners(target.Height);
        island.BeginAnimation(WidthProperty, new DoubleAnimation(target.Width, MorphDuration) { EasingFunction = MorphEase });
        island.BeginAnimation(HeightProperty, new DoubleAnimation(target.Height, MorphDuration) { EasingFunction = MorphEase });
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded)
            return;
        _isExpanded = expanded;
        if (!expanded)
            _pinnedTab = null;
        else if (EmberAvailable && (_ember.IsRecording || (_ember.IsClipping && !_media.IsPlaying)))
            _tab = Tab.Ember;

        var fadeIn = new DoubleAnimation(1, TimeSpan.FromMilliseconds(expanded ? 220 : 120)) { BeginTime = TimeSpan.FromMilliseconds(expanded ? 90 : 0) };
        var fadeOut = new DoubleAnimation(0, TimeSpan.FromMilliseconds(100));
        expandedView.BeginAnimation(OpacityProperty, expanded ? fadeIn : fadeOut);
        compactView.BeginAnimation(OpacityProperty, expanded ? fadeOut : fadeIn);
        expandedView.IsHitTestVisible = expanded;
        Refresh();
    }

    private void Tick()
    {
        var kind = CurrentKind();
        if (kind == CompactKind.Idle && !_isExpanded)
            compactText.Text = AppSettings.Current.ShowClock ? DateTime.Now.ToString("HH:mm") : "";
        headerClock.Text = DateTime.Now.ToString("ddd d MMM  HH:mm");

        if (waveform.Visibility == Visibility.Visible)
        {
            foreach (var child in waveform.Children)
            {
                if (child is Rectangle bar)
                    bar.BeginAnimation(HeightProperty, new DoubleAnimation(4 + _random.NextDouble() * 12, TimeSpan.FromMilliseconds(240)));
            }
        }
        UpdateTimeline();
        UpdateEmberTimers();
    }

    private void UpdateTimeline()
    {
        if (_isScrubbing || _media.Duration <= TimeSpan.Zero)
            return;
        var position = _media.PositionAt(DateTimeOffset.Now);
        SetScrubberFraction(position.TotalSeconds / _media.Duration.TotalSeconds);
        elapsedText.Text = Format(position);
        remainingText.Text = "-" + Format(_media.Duration - position);
    }

    private void UpdateEmberTimers()
    {
        var now = DateTimeOffset.Now;
        TimeSpan? shown = _ember.IsRecording ? _ember.ElapsedAt(now)
            : _ember.IsClipping && _ember.ClippingSince != null ? _ember.ClippingElapsedAt(now)
            : null;
        emberTimer.Text = shown is { } span ? Format(span) : "";
        compactTrailing.Text = emberTimer.Text;
    }

    private void SetScrubberFraction(double fraction)
    {
        var width = scrubber.ActualWidth;
        if (width <= 0)
            return;
        scrubberFill.Width = Math.Clamp(fraction, 0, 1) * width;
    }

    private static string Format(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
            span = TimeSpan.Zero;
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"m\:ss");
    }

    private void OnIslandMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        SetExpanded(true);
    }

    private void OnIslandMouseLeave(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        _collapseTimer.Start();
    }

    private void OnMediaTabClick(object sender, RoutedEventArgs e)
    {
        _pinnedTab = Tab.Media;
        Refresh();
    }

    private void OnEmberTabClick(object sender, RoutedEventArgs e)
    {
        _pinnedTab = Tab.Ember;
        Refresh();
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => _media.TogglePlayPause();
    private void OnNextClick(object sender, RoutedEventArgs e) => _media.Next();
    private void OnPreviousClick(object sender, RoutedEventArgs e) => _media.Previous();
    private void OnPauseClick(object sender, RoutedEventArgs e) => _ember.TogglePause();
    private void OnStopClick(object sender, RoutedEventArgs e) => _ember.StopRecording();
    private void OnClipClick(object sender, RoutedEventArgs e) => _ember.SaveClip();

    private void OnClippingClick(object sender, RoutedEventArgs e)
    {
        if (_ember.IsClipping)
            _ember.StopClipping();
        else
            _ember.StartClipping();
    }

    private double ScrubFraction(MouseEventArgs e) =>
        scrubber.ActualWidth > 0 ? Math.Clamp(e.GetPosition(scrubber).X / scrubber.ActualWidth, 0, 1) : 0;

    private void OnScrubberDown(object sender, MouseButtonEventArgs e)
    {
        if (!_media.CanSeek || _media.Duration <= TimeSpan.Zero)
            return;
        _isScrubbing = true;
        scrubber.CaptureMouse();
        PreviewScrub(ScrubFraction(e));
    }

    private void OnScrubberMove(object sender, MouseEventArgs e)
    {
        if (_isScrubbing)
            PreviewScrub(ScrubFraction(e));
    }

    private void OnScrubberUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isScrubbing)
            return;
        _isScrubbing = false;
        scrubber.ReleaseMouseCapture();
        _media.Seek(TimeSpan.FromSeconds(ScrubFraction(e) * _media.Duration.TotalSeconds));
        if (!island.IsMouseOver)
            _collapseTimer.Start();
    }

    private void PreviewScrub(double fraction)
    {
        SetScrubberFraction(fraction);
        var position = TimeSpan.FromSeconds(fraction * _media.Duration.TotalSeconds);
        elapsedText.Text = Format(position);
        remainingText.Text = "-" + Format(_media.Duration - position);
    }
}
