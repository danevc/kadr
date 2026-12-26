using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Windows.Media;

namespace Kadr;

public partial class KadrPlayer : UserControl, IDisposable
{
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(192, 165, 255));
    private static readonly Brush Unplayed = new SolidColorBrush(Color.FromRgb(92, 83, 106));
    private static readonly Geometry PlayShape = Geometry.Parse("M 4,3.4 Q 4,1.9 5.3,2.7 L 15.1,8.2 Q 16.4,9 15.1,9.8 L 5.3,15.3 Q 4,16.1 4,14.6 Z");
    private static readonly Geometry PauseShape = Geometry.Parse("M 4,2 H 7 V 16 H 4 Z M 11,2 H 14 V 16 H 11 Z");
    private static readonly TimeSpan Transition = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan ControlsFade = TimeSpan.FromMilliseconds(145);
    private static readonly TimeSpan ControlsIdle = TimeSpan.FromMilliseconds(720);
    private static readonly TimeSpan MinimumChapterSpacing = TimeSpan.FromMilliseconds(1);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer volumeSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer videoClickTimer = new() { Interval = TimeSpan.FromMilliseconds(GetDoubleClickTime()) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<Chapter> chapters = [];
    private readonly Dictionary<int, BitmapImage> previews = [];
    private readonly List<TimelineSegment> segments = [];
    private TimelineSegment? hoveredSegment;
    private double sidebarWidth = 319, sidebarDragOffset;
    private CancellationTokenSource? previewWork;
    private MpvPlayback? playback;
    private double playbackSpeed = 1, audibleVolume = .7;
    private bool muted;
    private bool stepping;
    private PlayerSettings settings = new();
    private ChapterDocument? info;
    private SystemMediaTransportControls? transport;
    private Chapter? active;
    private string? path;
    private string? rotationFileVersion;
    private int rotation, displayRotation;
    private TimeSpan duration, pendingPosition, pausedPosition;
    private TimeSpan? scrubPosition;
    private bool resumeAfterScrub;
    private DateTime lastMotion;
    private bool ready, playing, editing, sidebarOpen, dirty, saving, resumePlaying;
    private bool windowedSidebarOpen;
    private bool fullscreen;
    private bool volumeRevealed, opening;
    private Chapter? deleted;
    private int previewKey = -1;
    private long displayedSecond = -1;

    public KadrPlayer()
    {
        InitializeComponent();
        Volume.Value = PlaybackVolume.Load();
        if (Volume.Value > 0) audibleVolume = Volume.Value;
        UpdateMuteButton();
        Volume.ValueChanged += VolumeChanged;
        volumeSaveTimer.Tick += (_, _) => SaveVolume();
        UiText.Attach(Resources);
        timer.Tick += (_, _) => OnTimer();
        videoClickTimer.Tick += (_, _) =>
        {
            videoClickTimer.Stop();
            TogglePlay();
        };
        Loaded += (_, _) =>
        {
            if (lifetime.IsCancellationRequested) return;
            UiText.Changed += RefreshLanguage;
            RefreshLanguage();
            timer.Start();
        };
        Unloaded += (_, _) =>
        {
            UiText.Changed -= RefreshLanguage;
            timer.Stop();
            videoClickTimer.Stop();
            SaveVolume();
            HidePreview();
        };
    }

    public string? SourcePath => path;
    public PlayerSettings Settings => settings;
    public event Action? SourceChanged;
    public event Action? FullscreenRequested;
    internal event Action<IEnumerable<string>>? FilesSelected;
    internal bool EnableSystemMediaControls { get; set; }

    public void Dispose()
    {
        Dispatcher.VerifyAccess();
        if (lifetime.IsCancellationRequested) return;
        UiText.Changed -= RefreshLanguage;
        timer.Stop();
        videoClickTimer.Stop();
        SaveVolume();
        Volume.ValueChanged -= VolumeChanged;
        lifetime.Cancel();
        StopTrimWork();
        HidePreview();
        ReleaseMediaControls();
        RememberPosition();
        ClosePlayback();
    }

    private void RememberPosition()
    {
        if (path is not null && settings.RememberPosition && (ready || duration > TimeSpan.Zero))
            PlaybackPositions.Remember(path, ready ? Position : pendingPosition);
    }

    private void ReleaseMediaControls()
    {
        if (transport is null) return;
        transport.ButtonPressed -= TransportButtonPressed;
        transport.PlaybackStatus = MediaPlaybackStatus.Closed;
        transport.IsEnabled = false;
        transport = null;
    }

    private void RefreshLanguage()
    {
        UpdateMuteButton();
        UpdateEditorAvailability();
        PanelTitle.Text = editing ? UiText.Get("Редактор таймкодов", "Chapter editor") : UiText.Get("Таймкоды", "Chapters");
        System.Windows.Automation.AutomationProperties.SetName(PlayButton,
            playing ? UiText.Get("Пауза", "Pause") : UiText.Get("Воспроизведение", "Play"));
        RefreshRows();
        if (!saving) SetStatus(null);
    }

    public void ApplySettings(PlayerSettings updated)
    {
        Dispatcher.VerifyAccess();
        ArgumentNullException.ThrowIfNull(updated);
        var glowChanged = settings.ShowAmbientGlow != updated.ShowAmbientGlow;
        settings = updated;
        UiText.Use(updated.Language);
        if (glowChanged) UpdateAmbient();
    }

    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Filter = UiText.Get("Видео (*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.wmv;*.asf)|*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.wmv;*.asf|Все файлы|*.*", "Video (*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.wmv;*.asf)|*.mp4;*.m4v;*.mov;*.mkv;*.webm;*.wmv;*.asf|All files|*.*"), Multiselect = FilesSelected is not null
        };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        if (FilesSelected is { } handler) handler(picker.FileNames);
        else await OpenAsync(picker.FileName);
    }

    internal void ShowLoadingVideo()
    {
        Welcome.Visibility = Visibility.Collapsed;
        Stage.Background = Brushes.Black;
    }

    /// <summary>Starts opening a local video after resolving any unsaved chapter edits.</summary>
    public async Task<bool> OpenAsync(string file)
    {
        Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);
        if (opening || saving) return false;
        var fullPath = System.IO.Path.GetFullPath(file);
        if (!File.Exists(fullPath))
        {
            ShowWarning(UiText.Get($"Файл не найден.\n{fullPath}", $"File not found.\n{fullPath}"),
                UiText.Get("Кадр", "Kadr"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        opening = true;
        try
        {
            if (!await ConfirmCloseAsync()) return false;
            RememberPosition();
            LeaveTrim();
            ReleaseMediaControls();
            HidePreview();
            ClosePlayback();
            ready = playing = editing = dirty = false;
            UpdateAmbient();
            duration = pausedPosition = TimeSpan.Zero;
            active = deleted = null;
            scrubPosition = null;
            resumeAfterScrub = false;
            Timeline.ReleaseMouseCapture();
            info = null;
            rotationFileVersion = null;
            rotation = 0;
            PreviewImage.LayoutTransform = Transform.Identity;
            chapters.Clear();
            previews.Clear();
            displayedSecond = -1;
            TotalTime.Text = Stamp(TimeSpan.Zero);
            SetSidebar(false, animate: false);
            UpdateEditor();
            RefreshLanguage();
            DrawTimeline();
            ShowLoadingVideo();
            path = fullPath;
            SourceChanged?.Invoke();
            pendingPosition = settings.RememberPosition ? PlaybackPositions.Resume(path) : TimeSpan.Zero;
            resumePlaying = true;
            muted = settings.StartMuted;
            UpdateMuteButton();
            UpdateEditorAvailability();
            if (!StartPlayback(path)) return false;
            using var language = MediaText.Use(settings.Language);
            try
            {
                rotationFileVersion = MediaFiles.Version(path);
                var loaded = await ChapterStore.ReadAsync(path, lifetime.Token);
                if (lifetime.IsCancellationRequested) return false;
                info = loaded;
                chapters.AddRange(loaded.Chapters);
            }
            catch (OperationCanceledException) { return false; }
            catch (Exception e) { SetStatus(UiText.Get("Таймкоды недоступны. ", "Chapters are unavailable. ") + ErrorText(e)); }
            if (ready && chapters.Count > 0) SetSidebar(true);
            RefreshRows();
            DrawTimeline();
            UpdateEditorAvailability();
            return playback is not null;
        }
        finally { opening = false; }
    }

    private bool StartPlayback(string file)
    {
        try
        {
            playback = new MpvPlayback(QueueVideoUpdate);
            playback.SetVolume(Volume.Value);
            playback.Mute(muted);
            playback.SetSpeed(playbackSpeed);
            playback.Open(file);
            return true;
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException or
                                   EntryPointNotFoundException or InvalidOperationException)
        {
            MediaFailed(e is DllNotFoundException ? UiText.Get("Не найдена библиотека libmpv-2.dll.", "Could not find libmpv-2.dll.") : e.Message);
            return false;
        }
    }

    private void ClosePlayback(bool keepPicture = false)
    {
        playback?.Dispose();
        playback = null;
        stepping = false;
        if (keepPicture) return;
        Video.Source = null;
        LeadingBrush.ImageSource = TrailingBrush.ImageSource = null;
    }

    private int videoUpdateQueued;

    // libmpv calls from worker threads. Keep at most one update waiting on the UI thread.
    private void QueueVideoUpdate()
    {
        if (Interlocked.Exchange(ref videoUpdateQueued, 1) == 0)
            Dispatcher.InvokeAsync(RenderVideo, DispatcherPriority.Render);
    }

    private void RenderVideo()
    {
        Interlocked.Exchange(ref videoUpdateQueued, 0);
        playback?.ReadEvents(MediaOpened, VideoChanged, UpdateFrameStepPosition, MediaFailed);
        if (!ready || playback?.Render(Ambient.Visibility == Visibility.Visible, displayRotation) is not { } frame) return;
        if (Video.Source != frame)
        {
            if (Video.Source is null) Stage.SetResourceReference(Panel.BackgroundProperty, "StageBackground");
            Video.Source = frame;
        }
        if (LeadingBrush.ImageSource != playback.AmbientFrame)
            LeadingBrush.ImageSource = TrailingBrush.ImageSource = playback.AmbientFrame;
        UpdateFrameStepPosition();
    }

    private void UpdateFrameStepPosition()
    {
        if (!stepping || playback is null) return;
        pausedPosition = playback.Position;
        if (trim is not null && (pausedPosition < trim.Start || pausedPosition >= trim.End))
        {
            Seek(trim.Clamp(pausedPosition));
            return;
        }
        Tick();
    }

    private void MediaOpened()
    {
        if (playback is null || playback.Duration <= 0) return;
        var firstOpen = duration == TimeSpan.Zero;
        duration = TimeSpan.FromSeconds(playback.Duration);
        TotalTime.Text = Stamp(duration);
        ready = true;
        if (trim is not null) playback.SetEnd(trim.End);
        RegisterMediaControls();
        UpdateAmbient();
        var restore = pendingPosition < duration ? pendingPosition : TimeSpan.Zero;
        pausedPosition = restore;
        if (restore > TimeSpan.Zero) Seek(restore);
        SetPlaying(resumePlaying);
        if (firstOpen && chapters.Count > 0) SetSidebar(true);
        ShowControls();
        DrawTimeline();
        DrawTrim();
        UpdateEditorAvailability();
    }

    private void MediaFailed(string error)
    {
        ClosePlayback();
        ready = playing = false;
        UpdateEditorAvailability();
        Welcome.Visibility = Visibility.Visible;
        ShowWarning(UiText.Get("Не удалось воспроизвести видео.\n", "Could not play the video.\n") + error, UiText.Get("Кадр", "Kadr"),
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void MediaEnded()
    {
        SetPlaying(false);
        pausedPosition = trim?.End ?? duration;
        ShowControls();
    }

    private TimeSpan Position => playing && playback is not null ? playback.Position : pausedPosition;

    private void Seek(TimeSpan at)
    {
        if (!ready) return;
        var bounded = trim?.Clamp(at) ?? (at < TimeSpan.Zero ? TimeSpan.Zero : at > duration ? duration : at);
        stepping = false;
        pausedPosition = bounded;
        playback?.Seek(trim is not null && bounded == trim.End ? trim.LastPicture : bounded);
        Tick();
    }

    private void SetPlaying(bool play)
    {
        if (!ready || saving || playback is null) return;
        stepping = false;
        if (play && Position >= (trim?.End ?? duration)) Seek(trim?.Start ?? TimeSpan.Zero);
        if (!play) pausedPosition = Position;
        playback.Pause(!play);
        playing = play;
        if (transport is not null)
            transport.PlaybackStatus = play ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        UpdatePlayGlyph(play);
        System.Windows.Automation.AutomationProperties.SetName(PlayButton, play ? UiText.Get("Пауза", "Pause") : UiText.Get("Воспроизведение", "Play"));
        ShowControls();
    }

    private void UpdatePlayGlyph(bool play)
    {
        var shape = play ? PauseShape : PlayShape;
        if (ReferenceEquals(PlayGlyph.Data, shape)) return;
        PlayGlyph.Data = shape;
        if (!SystemParameters.ClientAreaAnimation) return;

        var duration = TimeSpan.FromMilliseconds(155);
        var scale = new DoubleAnimation(.78, 1, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        PlayGlyphScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        PlayGlyphScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
        PlayGlyph.BeginAnimation(OpacityProperty, new DoubleAnimation(.45, 1, duration)
        {
            FillBehavior = FillBehavior.Stop
        });
    }

    private void TogglePlay()
    {
        if (ready) SetPlaying(!playing);
    }

    private void RegisterMediaControls()
    {
        if (!EnableSystemMediaControls || transport is not null || path is null || Window.GetWindow(this) is not { } owner) return;
        try
        {
            var controls = SystemMediaTransportControlsInterop.GetForWindow(new WindowInteropHelper(owner).Handle);
            controls.IsPlayEnabled = true;
            controls.IsPauseEnabled = true;
            controls.DisplayUpdater.Type = MediaPlaybackType.Video;
            controls.DisplayUpdater.VideoProperties.Title = System.IO.Path.GetFileNameWithoutExtension(path);
            controls.DisplayUpdater.Update();
            controls.IsEnabled = true;
            controls.ButtonPressed += TransportButtonPressed;
            transport = controls;
        }
        catch (COMException e)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    private void TransportButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs e)
    {
        var button = e.Button;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!ready || saving || lifetime.IsCancellationRequested) return;
            if (button == SystemMediaTransportControlsButton.Play && !playing) SetPlaying(true);
            if (button == SystemMediaTransportControlsButton.Pause && playing) SetPlaying(false);
        });
    }

    private void PlayClicked(object sender, RoutedEventArgs e) => TogglePlay();
    private void VideoClicked(object sender, MouseButtonEventArgs e)
    {
        if (!IsKeyboardFocusWithin) Focus();
        if (!ready || saving) return;

        if (e.ClickCount == 2 && videoClickTimer.IsEnabled)
        {
            videoClickTimer.Stop();
            FullscreenRequested?.Invoke();
            return;
        }

        if (videoClickTimer.IsEnabled)
        {
            videoClickTimer.Stop();
            TogglePlay();
        }

        videoClickTimer.Start();
    }

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (e.NewValue > 0) audibleVolume = e.NewValue;
        playback?.SetVolume(e.NewValue);
        UpdateMuteButton();
        volumeSaveTimer.Stop();
        volumeSaveTimer.Start();
    }

    private void SaveVolume()
    {
        if (!volumeSaveTimer.IsEnabled) return;
        volumeSaveTimer.Stop();
        PlaybackVolume.Save(Volume.Value);
    }

    private void ToggleMute(object sender, RoutedEventArgs e)
    {
        muted = !(muted || Volume.Value == 0);
        if (!muted && Volume.Value == 0) Volume.Value = audibleVolume;
        playback?.Mute(muted);
        UpdateMuteButton();
    }

    private void UpdateMuteButton()
    {
        var silent = muted || Volume.Value == 0;
        VolumeWaves.Visibility = silent ? Visibility.Collapsed : Visibility.Visible;
        VolumeCross.Visibility = silent ? Visibility.Visible : Visibility.Collapsed;
        var action = silent ? UiText.Get("Включить звук", "Unmute") : UiText.Get("Выключить звук", "Mute");
        MuteButton.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(MuteButton, action);
    }

    private void VolumeHoverChanged(object sender, MouseEventArgs e)
    {
        var reveal = VolumeControls.IsMouseOver || Volume.IsMouseCaptured;
        if (reveal == volumeRevealed) return;
        volumeRevealed = reveal;
        if (reveal) VolumeReveal.Visibility = Visibility.Visible;
        VolumeReveal.IsHitTestVisible = reveal;

        var width = reveal ? Volume.Width : 0;
        var duration = TimeSpan.FromMilliseconds(reveal ? 175 : 145);
        if (SystemParameters.ClientAreaAnimation)
            VolumeReveal.BeginAnimation(WidthProperty, new DoubleAnimation(width, duration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        else
        {
            VolumeReveal.BeginAnimation(WidthProperty, null);
            VolumeReveal.Width = width;
        }

        Fade(VolumeReveal, reveal ? 1 : 0, () =>
        {
            if (!volumeRevealed) VolumeReveal.Visibility = Visibility.Collapsed;
        }, duration);
    }

    private void VolumePressed(object sender, MouseButtonEventArgs e)
    {
        Volume.Focus();
        if (!Volume.CaptureMouse()) return;
        UpdateVolume(e.GetPosition(Volume).X);
        e.Handled = true;
    }

    private void VolumeMoved(object sender, MouseEventArgs e)
    {
        if (Volume.IsMouseCaptured) UpdateVolume(e.GetPosition(Volume).X);
    }

    private void VolumeReleased(object sender, MouseButtonEventArgs e)
    {
        if (!Volume.IsMouseCaptured) return;
        UpdateVolume(e.GetPosition(Volume).X);
        Volume.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void UpdateVolume(double x)
    {
        var track = Volume.Template.FindName("PART_Track", Volume) as Track;
        var halfKnob = (track?.Thumb?.ActualWidth ?? 0) / 2;
        var fraction = Math.Clamp((x - halfKnob) / Math.Max(1, Volume.ActualWidth - 2 * halfKnob), 0, 1);
        Volume.Value = Volume.Minimum + (Volume.Maximum - Volume.Minimum) * fraction;
    }
    private void SpeedClicked(object sender, RoutedEventArgs e)
    {
        SpeedOptions.Children.Clear();
        foreach (var speed in new[] { .25, .5, .75, 1, 1.25, 1.5, 2 })
        {
            var label = $"{speed:0.##}×";
            var item = new Button
            {
                Content = label,
                Background = playbackSpeed == speed ? new SolidColorBrush(Color.FromRgb(68, 51, 91)) : Brushes.Transparent,
                Foreground = playbackSpeed == speed ? Accent : (Brush)FindResource("Ink"),
                Padding = new Thickness(12, 6, 12, 6)
            };
            item.Click += (_, _) =>
            {
                playbackSpeed = speed;
                playback?.SetSpeed(speed);
                SpeedButton.Content = label;
                SpeedMenu.IsOpen = false;
            };
            SpeedOptions.Children.Add(item);
        }
        SpeedMenu.IsOpen = true;
    }

    private void SpeedClosed(object? sender, EventArgs e)
    {
        if (Stage.IsMouseOver) ShowControls();
        else if (playing && !editing) HideControls();
    }

    private void RotateClicked(object sender, RoutedEventArgs e)
    {
        if (!RotateButton.IsEnabled || playback is null) return;
        rotation = (rotation + 90) % 360;
        PreviewImage.LayoutTransform = new RotateTransform(rotation);
        VideoChanged();
    }

    private void VideoChanged()
    {
        UpdateAmbient();
        UpdateRotationButtons();
    }

    private void UpdateRotationButtons()
    {
        RotateButton.IsEnabled = ready && !saving && trim is null && playback is { VideoWidth: > 0 };
        SaveRotationButton.Visibility = trim is null && rotation != 0 && MediaFiles.CanWriteRotation(path)
            ? Visibility.Visible : Visibility.Collapsed;
        SaveRotationButton.IsEnabled = RotateButton.IsEnabled && rotationFileVersion is not null;
    }

    private async void SaveRotationClicked(object sender, RoutedEventArgs e)
    {
        if (!SaveRotationButton.IsEnabled || rotation == 0 || path is null || rotationFileVersion is null) return;
        var dialog = new UnsavedChaptersWindow(Window.GetWindow(this), confirmWrite: true, heading: "ConfirmRotationWrite");
        dialog.ShowDialog();
        if (dialog.Choice != MessageBoxResult.Yes) return;

        pendingPosition = Position;
        resumePlaying = playing;
        SetPlaying(false);
        saving = true;
        ready = false;
        HidePreview();
        ClosePlayback();
        UpdateEditorAvailability();
        UpdateEditor();
        using var language = MediaText.Use(settings.Language);
        try
        {
            rotationFileVersion = await MediaFiles.WriteRotation(path, rotationFileVersion, rotation, lifetime.Token);
            if (info is not null) info = new ChapterDocument(path, info.Info with { Version = rotationFileVersion });
            rotation = 0;
            previews.Clear();
            PreviewImage.LayoutTransform = Transform.Identity;
            UpdateRotationButtons();
        }
        catch (Exception error)
        {
            ShowWarning(UiText.Get("Не удалось сохранить поворот. ", "Could not save rotation. ") + error.Message,
                UiText.Get("Кадр", "Kadr"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            saving = false;
            UpdateEditor();
            if (!lifetime.IsCancellationRequested) StartPlayback(path);
        }
    }

    private void OnTimer()
    {
        if (playing && (playback?.EndReached == true || (trim is not null && Position >= trim.End))) MediaEnded();
        Tick();
    }

    private void Tick()
    {
        if (!ready) return;
        var position = scrubPosition ?? Position;
        if (Controls.Visibility == Visibility.Visible)
        {
            if (displayedSecond != (long)position.TotalSeconds)
            {
                displayedSecond = (long)position.TotalSeconds;
                ElapsedTime.Text = Stamp(position);
            }
            if (trim is not null) DrawTrimPlayhead(position);
            else UpdateTimelineProgress(position);
        }
        var current = chapters.LastOrDefault(c => c.Start <= position);
        if (current != active)
        {
            active = current;
            UpdateCurrentChapterLabel();
            if (!editing) RefreshRows();
        }
        if (playing && !editing && !SpeedMenu.IsOpen && !Controls.IsMouseOver && !Volume.IsMouseCaptured &&
            DateTime.UtcNow - lastMotion >= ControlsIdle) HideControls();
    }

    internal static string Stamp(TimeSpan t, bool milliseconds = false) =>
        $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}" + (milliseconds ? $".{t.Milliseconds:000}" : "");

    private void ShowControls()
    {
        lastMotion = DateTime.UtcNow;
        Stage.ForceCursor = false;
        Stage.Cursor = null;
        if (!ready || (Controls.Visibility == Visibility.Visible && Controls.IsHitTestVisible)) return;
        if (Controls.Visibility != Visibility.Visible) Controls.Opacity = 0;
        Controls.Visibility = Visibility.Visible;
        Controls.IsHitTestVisible = true;
        Tick();
        Fade(Controls, 1);
    }

    private void HideControls()
    {
        if (trim is not null) return;
        if (Stage.IsMouseOver && Stage.Cursor != Cursors.None)
        {
            Stage.Cursor = Cursors.None;
            Stage.ForceCursor = true;
        }
        if (!Controls.IsHitTestVisible) return;
        Controls.IsHitTestVisible = false;
        Fade(Controls, 0, () => { if (!Controls.IsHitTestVisible) Controls.Visibility = Visibility.Collapsed; }, ControlsFade);
        HidePreview();
    }

    internal static void Fade(UIElement element, double to, Action? complete = null, TimeSpan? duration = null)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = to;
            complete?.Invoke();
            return;
        }
        var animation = new DoubleAnimation(to, duration ?? Transition) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        animation.Completed += (_, _) => complete?.Invoke();
        element.BeginAnimation(OpacityProperty, animation);
    }

    private void StageMoved(object sender, MouseEventArgs e) => ShowControls();
    private void StageResized(object sender, SizeChangedEventArgs e) => UpdateAmbient();

    internal void UpdateAmbient()
    {
        var stageWidth = Stage.ActualWidth;
        var stageHeight = Stage.ActualHeight;
        var videoWidth = playback?.VideoWidth ?? 0;
        var videoHeight = playback?.VideoHeight ?? 0;
        if (!ready || videoWidth <= 0 || videoHeight <= 0 || stageWidth <= 0 || stageHeight <= 0)
        {
            Ambient.Visibility = AmbientShade.Visibility = Visibility.Collapsed;
            return;
        }

        // The software render target is unrotated when libmpv leaves rotation in its output parameters.
        var fileRotation = playback?.VideoRotation ?? 0;
        var angle = (rotation + (fileRotation % 90 == 0 ? fileRotation : 0) + 360) % 360;
        if (angle != displayRotation)
        {
            displayRotation = angle;
            Video.LayoutTransform = angle == 0 ? Transform.Identity : new RotateTransform(angle);
        }
        var sideways = angle is 90 or 270;
        var ratio = sideways ? (double)videoHeight / videoWidth : (double)videoWidth / videoHeight;
        var frameWidth = Math.Min(stageWidth, stageHeight * ratio);
        var frameHeight = Math.Min(stageHeight, stageWidth / ratio);
        FrameSurface.Width = frameWidth;
        FrameSurface.Height = frameHeight;
        var dpi = VisualTreeHelper.GetDpi(Stage);
        playback?.SetViewport(videoWidth, videoHeight,
            (sideways ? frameHeight : frameWidth) * dpi.DpiScaleX,
            (sideways ? frameWidth : frameHeight) * dpi.DpiScaleY);
        QueueVideoUpdate();
        if (!settings.ShowAmbientGlow)
        {
            Ambient.Visibility = AmbientShade.Visibility = Visibility.Collapsed;
            return;
        }

        var horizontalGap = (stageWidth - frameWidth) / 2;
        var verticalGap = (stageHeight - frameHeight) / 2;
        var letterboxed = verticalGap > 1;
        Ambient.Visibility = letterboxed || horizontalGap > 1 ? Visibility.Visible : Visibility.Collapsed;
        AmbientShade.Visibility = letterboxed ? Visibility.Visible : Visibility.Collapsed;

        // Extend each field under the picture and beyond the window so the blur keeps its strength at the seam.
        const double bleed = 96;
        const double sample = .16;
        if (letterboxed)
        {
            var overlap = Math.Min(bleed, frameHeight / 2);
            LeadingBrush.Viewbox = new Rect(0, 0, 1, sample);
            TrailingBrush.Viewbox = new Rect(0, 1 - sample, 1, sample);
            PlaceAmbient(AmbientLeading, 0, -bleed, frameWidth, verticalGap + bleed + overlap);
            PlaceAmbient(AmbientTrailing, 0, verticalGap + frameHeight - overlap, frameWidth, verticalGap + bleed + overlap);
            AmbientTopEdge.Offset = verticalGap / stageHeight;
            AmbientBottomEdge.Offset = 1 - AmbientTopEdge.Offset;
        }
        else if (horizontalGap > 1)
        {
            var overlap = Math.Min(bleed, frameWidth / 2);
            LeadingBrush.Viewbox = new Rect(0, 0, sample, 1);
            TrailingBrush.Viewbox = new Rect(1 - sample, 0, sample, 1);
            PlaceAmbient(AmbientLeading, -bleed, 0, horizontalGap + bleed + overlap, frameHeight);
            PlaceAmbient(AmbientTrailing, horizontalGap + frameWidth - overlap, 0, horizontalGap + bleed + overlap, frameHeight);
        }
    }

    private static void PlaceAmbient(Rectangle field, double x, double y, double width, double height)
    {
        Canvas.SetLeft(field, x);
        Canvas.SetTop(field, y);
        field.Width = width;
        field.Height = height;
    }

    private void StageLeft(object sender, MouseEventArgs e)
    {
        if (Volume.IsMouseCaptured || Timeline.IsMouseCaptured) return;
        HidePreview();
        if (playing && !editing && !SpeedMenu.IsOpen) HideControls();
    }
    private void TimelineResized(object sender, SizeChangedEventArgs e) => DrawTimeline();

    private void DrawTimeline()
    {
        if (!ready) return;
        Timeline.Children.Clear();
        segments.Clear();
        hoveredSegment = null;
        var width = Timeline.ActualWidth;
        if (width <= 0) return;
        var cuts = chapters.Select(c => c.Start).Where(at => at > TimeSpan.Zero && at < duration)
            .Append(TimeSpan.Zero).Append(duration).Distinct().Order().ToArray();
        for (int i = 0; i + 1 < cuts.Length; i++)
        {
            var start = width * (cuts[i] / duration);
            var end = width * (cuts[i + 1] / duration);
            var span = end - start;
            var inset = Math.Min(2, span / 4);
            var x = start + (i == 0 ? 0 : inset);
            var length = end - x - (i + 2 == cuts.Length ? 0 : inset);
            var segment = new TimelineSegment(cuts[i + 1], x, length);
            segments.Add(segment);
            Timeline.Children.Add(segment.Element);
        }
        UpdateTimelineProgress(scrubPosition ?? Position);
        if (Timeline.IsMouseOver) HoverSegment(HoverTime(Mouse.GetPosition(Timeline).X));
    }

    private void UpdateTimelineProgress(TimeSpan at)
    {
        var cursor = Timeline.ActualWidth * Math.Clamp(at / duration, 0, 1);
        foreach (var segment in segments) segment.DrawProgress(cursor);
    }

    private void HoverSegment(TimeSpan? at)
    {
        var next = at is null ? null : segments.FirstOrDefault(segment => at < segment.End) ?? segments.LastOrDefault();
        if (hoveredSegment == next) return;
        hoveredSegment?.Highlight(false);
        hoveredSegment = next;
        hoveredSegment?.Highlight(true);
    }

    private sealed class TimelineSegment
    {
        private const double Thickness = 6;
        private readonly ScaleTransform scale = new(1, 1);
        private readonly RectangleGeometry progress = new();
        private readonly double x, width;

        public TimelineSegment(TimeSpan end, double x, double width)
        {
            End = end;
            this.x = x;
            this.width = width;
            Element = new Grid
            {
                Width = width, Height = Thickness, IsHitTestVisible = false,
                RenderTransform = scale, RenderTransformOrigin = new Point(.5, .5)
            };
            Element.Children.Add(new Rectangle { Fill = Unplayed, RadiusX = 2, RadiusY = 2 });
            Element.Children.Add(new Rectangle { Fill = Accent, RadiusX = 2, RadiusY = 2, Clip = progress });
            Canvas.SetLeft(Element, x);
            Canvas.SetTop(Element, 8);
        }

        public Grid Element { get; }
        public TimeSpan End { get; }

        public void DrawProgress(double cursor)
        {
            var visible = Math.Clamp(cursor - x, 0, width);
            if (progress.Rect.Width != visible || progress.Rect.Height != Thickness)
                progress.Rect = new Rect(0, 0, visible, Thickness);
        }

        public void Highlight(bool active)
        {
            var height = active ? 1.65 : 1;
            if (!SystemParameters.ClientAreaAnimation) { scale.ScaleY = height; return; }
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(height, ControlsFade));
        }
    }

    private TimeSpan HoverTime(double x) =>
        duration * Math.Clamp(x / Math.Max(1, Timeline.ActualWidth), 0, 1);

    private void TimelinePressed(object sender, MouseButtonEventArgs e)
    {
        if (!ready || saving || !Timeline.CaptureMouse()) return;
        resumeAfterScrub = playing;
        if (playing) SetPlaying(false);
        scrubPosition = HoverTime(e.GetPosition(Timeline).X);
        Tick();
        e.Handled = true;
    }

    private void TimelineReleased(object sender, MouseButtonEventArgs e)
    {
        if (scrubPosition is null) return;
        scrubPosition = HoverTime(e.GetPosition(Timeline).X);
        Timeline.ReleaseMouseCapture();
        FinishScrub();
        e.Handled = true;
    }

    private void TimelineCaptureLost(object sender, MouseEventArgs e) => FinishScrub();

    private void FinishScrub()
    {
        if (scrubPosition is not { } target) return;
        scrubPosition = null;
        Seek(target);
        if (resumeAfterScrub && target < duration) SetPlaying(true);
        if (!Timeline.IsMouseOver) HidePreview();
    }

    private async void TimelineMoved(object sender, MouseEventArgs e)
    {
        if (!ready || path is null || saving) return;
        var time = HoverTime(e.GetPosition(Timeline).X);
        if (scrubPosition is not null)
        {
            scrubPosition = time;
            Tick();
        }
        HoverSegment(time);
        var chapter = chapters.LastOrDefault(c => c.Start <= time);
        PreviewLabel.Text = chapter is null ? Stamp(time) : $"{Stamp(time)}  ·  {chapter.Name}";
        Canvas.SetLeft(PreviewCard, Math.Clamp(e.GetPosition(Stage).X - 92, 0, Math.Max(0, Stage.ActualWidth - 184)));
        Canvas.SetTop(PreviewCard, Math.Max(0, Timeline.TranslatePoint(new Point(), Stage).Y - 146));
        if (PreviewLayer.Visibility != Visibility.Visible)
        {
            PreviewLayer.Opacity = 0;
            PreviewLayer.Visibility = Visibility.Visible;
            Fade(PreviewLayer, 1);
        }
        var key = Math.Max(0, (int)Math.Min(time.TotalSeconds * 2, Math.Ceiling(duration.TotalSeconds * 2) - 1));
        if (key == previewKey) return;
        previewKey = key;
        previewWork?.Cancel();
        if (previews.TryGetValue(key, out var cached))
        {
            PreviewImage.Source = cached;
            return;
        }
        PreviewImage.Source = null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        previewWork = request;
        try
        {
            await Task.Delay(105, request.Token);
            var image = await VideoPreview.Frame(path, TimeSpan.FromSeconds(key * .5), 260, request.Token);
            if (request.IsCancellationRequested) return;
            if (previews.Count >= 30) previews.Remove(previews.Keys.First());
            previews[key] = image;
            PreviewImage.Source = image;
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
        finally { if (previewWork == request) previewWork = null; }
    }

    private void TimelineLeft(object sender, MouseEventArgs e)
    {
        if (!Timeline.IsMouseCaptured) HidePreview();
    }
    private void HidePreview()
    {
        HoverSegment(null);
        previewWork?.Cancel();
        previewKey = -1;
        PreviewLayer.Visibility = Visibility.Collapsed;
    }

    private void TogglePanel(object sender, RoutedEventArgs e) => SetSidebar(!sidebarOpen);
    private void SetSidebar(bool open, bool animate = true)
    {
        if (sidebarOpen == open) return;
        sidebarOpen = open;
        var from = Sidebar.Visibility == Visibility.Visible ? Sidebar.Width : 0;
        var to = open ? FitSidebar(sidebarWidth) : 0;
        Sidebar.Visibility = Visibility.Visible;
        Sidebar.BeginAnimation(WidthProperty, null);
        Sidebar.Width = to;
        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            Sidebar.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        var animation = new DoubleAnimation(from, to, Transition)
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        animation.Completed += (_, _) => { if (!sidebarOpen) Sidebar.Visibility = Visibility.Collapsed; };
        Sidebar.BeginAnimation(WidthProperty, animation);
    }

    private double FitSidebar(double width) => Math.Clamp(width, 245, Math.Clamp(Workspace.ActualWidth - 485, 245, 640));

    private void WorkspaceResized(object sender, SizeChangedEventArgs e)
    {
        if (!sidebarOpen || !e.WidthChanged) return;
        Sidebar.BeginAnimation(WidthProperty, null);
        Sidebar.Width = FitSidebar(sidebarWidth);
    }

    private void SidebarDragStarted(object sender, DragStartedEventArgs e) =>
        sidebarDragOffset = Sidebar.Width - (Workspace.ActualWidth - Mouse.GetPosition(Workspace).X);

    private void SidebarDragged(object sender, DragDeltaEventArgs e)
    {
        if (!sidebarOpen) return;
        Sidebar.BeginAnimation(WidthProperty, null);
        sidebarWidth = FitSidebar(Workspace.ActualWidth - Mouse.GetPosition(Workspace).X + sidebarDragOffset);
        Sidebar.Width = sidebarWidth;
    }

    private void UpdateEditorAvailability()
    {
        UpdateRotationButtons();
        UpdateTrimButton();
        EditButton.IsEnabled = ready && !saving && trim is null && info is not null && ChapterStore.CanWrite(path);
        EditButton.ToolTip = ChapterStore.CanWrite(path) ? UiText.Get("Редактировать таймкоды", "Edit chapters")
            : UiText.Get("Запись таймкодов доступна для MP4, M4V, MOV, MKV, WebM, WMV и ASF", "Saving chapters is available for MP4, M4V, MOV, MKV, WebM, WMV, and ASF");
        ToolTipService.SetShowOnDisabled(EditButton, true);
    }

    private void EnterEditor(object sender, RoutedEventArgs e)
    {
        if (!EditButton.IsEnabled) return;
        editing = true;
        SetPlaying(false);
        SetSidebar(true);
        SetStatus(null);
        UpdateEditor();
        EditorTools.Opacity = 0;
        Fade(EditorTools, 1);
    }

    private void UpdateEditor()
    {
        UpdateTrimButton();
        PanelTitle.Text = editing ? UiText.Get("Редактор таймкодов", "Chapter editor") : UiText.Get("Таймкоды", "Chapters");
        EditButton.Visibility = HideChapterPanelButton.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        CloseEditorButton.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        CloseEditorButton.IsEnabled = !saving;
        ChapterRows.IsEnabled = !saving;
        EditorTools.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        EditorTools.IsEnabled = !saving;
        RefreshRows();
    }

    private void UpdateCurrentChapterLabel()
    {
        var label = active is null ? UiText.Get("Таймкоды", "Chapters")
            : string.IsNullOrWhiteSpace(active.Name) ? UiText.Get("Без названия", "Untitled") : active.Name;
        CurrentChapterLabel.Text = label;
        System.Windows.Automation.AutomationProperties.SetName(PanelButton, label);
    }

    private void RefreshRows()
    {
        UpdateCurrentChapterLabel();
        ChapterRows.Children.Clear();
        if (chapters.Count == 0)
        {
            ChapterRows.Children.Add(new TextBlock
            {
                Text = UiText.Get("В этом видео пока нет таймкодов", "This video has no chapters yet"), Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(8, 12, 0, 0)
            });
        }
        foreach (var item in chapters)
        {
            if (editing)
            {
                ChapterRows.Children.Add(new ChapterEditRow(this, item));
                continue;
            }

            var highlight = item == active;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock
            {
                Text = Stamp(item.Start), Style = (Style)FindResource("Timestamp"), Margin = new Thickness(0, 0, 9, 0),
                Foreground = highlight ? (Brush)FindResource("TimePrimary") : (Brush)FindResource("TimeSecondary")
            });
            var label = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Name) ? UiText.Get("Без названия", "Untitled") : item.Name,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var button = new Button
            {
                Style = (Style)FindResource("ChapterRowButton"),
                Content = row, ToolTip = label.Text, Padding = new Thickness(9, 10, 7, 10),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = highlight
                    ? new SolidColorBrush(Color.FromRgb(52, 40, 72)) : Brushes.Transparent
            };
            button.Click += (_, _) => Seek(item.Start);
            button.Margin = new Thickness(0, 0, 0, 4);
            ChapterRows.Children.Add(button);
        }
        UpdateChapterSaveAvailability();
    }

    private IEnumerable<ChapterEditRow> ChapterEditRows => ChapterRows.Children.OfType<ChapterEditRow>();

    internal TimeSpan ChapterDuration => duration;
    internal TimeSpan ChapterPosition => Position;

    internal void UpdateChapterSaveAvailability() =>
        SaveButton.IsEnabled = editing && !saving && (dirty || ChapterEditRows.Any(row => row.HasTimeDraft));

    private bool CommitChapterTimes()
    {
        foreach (var row in ChapterEditRows)
            if (!row.CommitTime()) return false;
        return true;
    }

    private void CopyChapters(object sender, RoutedEventArgs e)
    {
        if (!editing || saving || !CommitChapterTimes()) return;
        if (chapters.Count == 0)
        {
            SetStatus(UiText.Get("В списке пока нет таймкодов.", "There are no chapters to copy."));
            return;
        }
        try
        {
            Clipboard.SetDataObject(ChapterText.Format(chapters), true);
            SetStatus(UiText.Get($"Таймкоды скопированы ({chapters.Count}).", $"Copied {chapters.Count} chapters."));
        }
        catch (ExternalException)
        {
            SetStatus(UiText.Get("Не удалось скопировать таймкоды. Попробуйте ещё раз.", "Could not copy chapters. Try again."));
        }
    }

    private void ImportChapters(object sender, RoutedEventArgs e)
    {
        if (!editing || !ready || saving || !CommitChapterTimes()) return;
        SetPlaying(false);
        var dialog = new ImportChaptersWindow(Window.GetWindow(this), duration);
        if (dialog.ShowDialog() != true) return;
        var added = 0;
        foreach (var chapter in dialog.Chapters)
        {
            if (!IsChapterTimeAvailable(chapter.Start)) continue;
            chapters.Add(chapter);
            added++;
        }
        if (added > 0) Changed();
        SetStatus(UiText.Get($"Добавлено: {added}. Совпадений пропущено: {dialog.Chapters.Count - added}.", $"Added {added}. Skipped {dialog.Chapters.Count - added} duplicates."));
    }

    private void AddChapter(object sender, RoutedEventArgs e)
    {
        if (!editing || !ready || saving || !CommitChapterTimes()) return;
        SetPlaying(false);
        var current = Position;
        if (FindNewChapterTime(current) is not { } at)
        {
            SetStatus(current >= duration
                ? UiText.Get("Перемотайте немного назад, чтобы добавить таймкод.", "Seek back a little to add a chapter.")
                : UiText.Get("До конца видео нет свободного места для нового таймкода.", "There is no room for another chapter before the end of the video."));
            return;
        }
        chapters.Add(new Chapter(at, UiText.Get($"Таймкод {chapters.Count + 1}", $"Chapter {chapters.Count + 1}")));
        Changed();
        if (at != current) Seek(at);
    }

    private TimeSpan? FindNewChapterTime(TimeSpan current)
    {
        if (current < TimeSpan.Zero || current >= duration) return null;
        if (IsChapterTimeAvailable(current)) return current;

        var step = TimeSpan.FromSeconds(5);
        for (var candidate = current + step; candidate < duration; candidate += step)
            if (IsChapterTimeAvailable(candidate)) return candidate;

        // A shorter gap is useful near the end, where a five-second step would leave the video.
        var interval = duration - current;
        var shorter = current + TimeSpan.FromTicks(Math.Min(TimeSpan.TicksPerSecond, interval.Ticks / 2));
        if (IsChapterTimeAvailable(shorter)) return shorter;

        var next = current + MinimumChapterSpacing;
        foreach (var chapter in chapters)
            if ((chapter.Start - next).Duration() < MinimumChapterSpacing)
                next = chapter.Start + MinimumChapterSpacing;
        return IsChapterTimeAvailable(next) ? next : null;
    }

    private bool ValidateTime(TimeSpan at, Chapter? except)
    {
        if (IsChapterTimeAvailable(at, except)) return true;
        SetStatus(UiText.Get("Выберите время внутри видео, где ещё нет таймкода.", "Choose a time in the video that does not already have a chapter."));
        return false;
    }

    private bool IsChapterTimeAvailable(TimeSpan at, Chapter? except = null) =>
        at >= TimeSpan.Zero && at < duration &&
        chapters.All(c => c == except || (c.Start - at).Duration() >= MinimumChapterSpacing);

    private void Changed(bool refreshRows = true)
    {
        dirty = true;
        chapters.Sort((a, b) => a.Start.CompareTo(b.Start));
        if (refreshRows) RefreshRows();
        DrawTimeline();
        UpdateChapterSaveAvailability();
        SetStatus(null);
    }

    internal bool ReplaceChapter(Chapter original, Chapter replacement)
    {
        if (original == replacement) return true;
        if (!editing || saving) return false;
        var index = chapters.IndexOf(original);
        if (index < 0) return false;

        var timeChanged = original.Start != replacement.Start;
        if (timeChanged && !ValidateTime(replacement.Start, original)) return false;
        chapters[index] = replacement;
        Changed(refreshRows: false);
        if (timeChanged)
        {
            SetPlaying(false);
            Seek(replacement.Start);
        }
        active = chapters.LastOrDefault(c => c.Start <= Position);
        UpdateCurrentChapterLabel();
        return true;
    }

    internal void DeleteChapter(Chapter chapter)
    {
        if (!editing || saving) return;
        var name = string.IsNullOrWhiteSpace(chapter.Name) ? UiText.Get("Без названия", "Untitled") : chapter.Name;
        var dialog = new ConfirmDeleteWindow(Window.GetWindow(this), $"{Stamp(chapter.Start, true)}   ·   {name}");
        if (dialog.ShowDialog() != true || !chapters.Remove(chapter)) return;
        deleted = chapter;
        Changed();
        SetStatus(UiText.Get("Таймкод удалён. Ctrl+Z отменяет удаление.", "Chapter deleted. Press Ctrl+Z to undo."));
    }

    private void UndoDeletion()
    {
        if (deleted is null || !ValidateTime(deleted.Start, null)) return;
        chapters.Add(deleted);
        deleted = null;
        Changed();
    }

    private void StepFrame(int direction)
    {
        if (!ready || playback is null || saving) return;
        if (playing) SetPlaying(false);
        if (trim is not null && ((direction < 0 && Position <= trim.Start) || (direction > 0 && Position >= trim.End))) return;
        stepping = true;
        playback.Step(direction);
    }

    internal void SetStatus(string? text)
    {
        Status.Text = text ?? "";
        Status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string ErrorText(Exception error) => error is Win32Exception
        ? UiText.Get("Проверьте, доступны ли FFmpeg и FFprobe через PATH.", "Make sure FFmpeg and FFprobe are available on PATH.") : error.Message;

    private void Report(string text)
    {
        SetStatus(text);
        if (!sidebarOpen) SetSidebar(true);
    }

    private async void SaveClicked(object sender, RoutedEventArgs e) => await ConfirmAndSave();

    private async Task ConfirmAndSave()
    {
        if (!editing || saving || !CommitChapterTimes() || !dirty) return;
        var dialog = new UnsavedChaptersWindow(Window.GetWindow(this), confirmWrite: true);
        dialog.ShowDialog();
        if (dialog.Choice == MessageBoxResult.Yes) await Save();
    }

    private async Task<bool> Save()
    {
        if (!editing || saving || path is null || info is null) return !dirty;
        if (!CommitChapterTimes()) return false;
        if (!dirty) return true;
        if (chapters.Any(c => string.IsNullOrWhiteSpace(c.Name)))
        {
            Report(UiText.Get("Введите название каждого таймкода перед сохранением.", "Give each chapter a name before saving."));
            return false;
        }
        pendingPosition = Position;
        resumePlaying = playing;
        SetPlaying(false);
        saving = true;
        ready = false;
        UpdateAmbient();
        HidePreview();
        ClosePlayback();
        UpdateRotationButtons();
        UpdateEditor();
        SetStatus(UiText.Get("Сохраняем таймкоды в файл…", "Saving chapters to the file…"));
        using var language = MediaText.Use(settings.Language);
        try
        {
            info = await ChapterStore.WriteAsync(info, chapters, duration, lifetime.Token);
            rotationFileVersion = info.Info.Version;
            dirty = false;
            deleted = null;
            SetStatus(UiText.Get("Таймкоды сохранены в файл", "Chapters saved to the file"));
            return true;
        }
        catch (Exception e)
        {
            Report(UiText.Get("Сохранение не удалось. ", "Could not save. ") + ErrorText(e));
            return false;
        }
        finally
        {
            saving = false;
            UpdateEditor();
            if (!lifetime.IsCancellationRequested) StartPlayback(path);
        }
    }

    private MessageBoxResult AskToSave()
    {
        var dialog = new UnsavedChaptersWindow(Window.GetWindow(this));
        dialog.ShowDialog();
        return dialog.Choice;
    }

    private async void Done(object sender, RoutedEventArgs e)
    {
        if (saving) return;
        if (dirty || ChapterEditRows.Any(row => row.HasTimeDraft))
        {
            var answer = AskToSave();
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !await Save())) return;
            if (answer == MessageBoxResult.No)
            {
                chapters.Clear();
                chapters.AddRange(info!.Chapters);
                dirty = false;
                DrawTimeline();
            }
        }
        editing = false;
        deleted = null;
        SetStatus(null);
        UpdateEditor();
    }

    /// <summary>Checks whether the host may close the player without losing unsaved edits.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        Dispatcher.VerifyAccess();
        if (saving) return false;
        if (!dirty && !ChapterEditRows.Any(row => row.HasTimeDraft)) return true;
        return AskToSave() switch
        {
            MessageBoxResult.No => true,
            MessageBoxResult.Yes => await Save(),
            _ => false
        };
    }

    public void SetFullscreen(bool value)
    {
        Dispatcher.VerifyAccess();
        if (fullscreen == value) return;
        fullscreen = value;
        if (value) windowedSidebarOpen = sidebarOpen;
        SetSidebar(!value && trim is null && (windowedSidebarOpen || editing), animate: false);
    }

    private void FullscreenClicked(object sender, RoutedEventArgs e) => FullscreenRequested?.Invoke();

    private void ShowWarning(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        if (Window.GetWindow(this) is { } owner) MessageBox.Show(owner, text, title, buttons, image);
        else MessageBox.Show(text, title, buttons, image);
    }

    internal async void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ChapterEditRows.Any(row => row.CancelTimeDrag()))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && SpeedMenu.IsOpen)
        {
            SpeedMenu.IsOpen = false;
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && trim is not null && !fullscreen)
        {
            e.Handled = true;
            CancelTrim();
            return;
        }
        var modifiers = Keyboard.Modifiers;
        var typing = Keyboard.FocusedElement is TextBoxBase;
        if (!typing &&
            (modifiers & ~(ModifierKeys.Control | ModifierKeys.Shift)) == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.Space:
                    e.Handled = true;
                    if (!e.IsRepeat && modifiers == ModifierKeys.None) TogglePlay();
                    return;
                case Key.Left:
                case Key.Right:
                    e.Handled = true;
                    if (!ready || saving) return;
                    var direction = e.Key == Key.Left ? -1 : 1;
                    if (modifiers == ModifierKeys.None) Seek(Position + TimeSpan.FromSeconds(settings.SeekSeconds * direction));
                    else StepFrame(direction);
                    return;
                case Key.Up:
                case Key.Down:
                    e.Handled = true;
                    var volumeStep = e.Key == Key.Up ? Volume.SmallChange : -Volume.SmallChange;
                    Volume.Value = Math.Clamp(Volume.Value + volumeStep, Volume.Minimum, Volume.Maximum);
                    ShowControls();
                    return;
            }
        }
        if (modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.O) { OpenFile(sender, e); e.Handled = true; }
            if (e.Key == Key.S && editing) { e.Handled = true; await ConfirmAndSave(); }
            if (e.Key == Key.S && trim is not null) { e.Handled = true; await SaveTrim(); }
            if (e.Key == Key.Z && editing && !typing)
            { UndoDeletion(); e.Handled = true; }
            return;
        }
        if (FullscreenRequested is not null && (e.Key == Key.F11 || (e.Key == Key.Escape && fullscreen)))
        { FullscreenRequested?.Invoke(); e.Handled = true; }
    }
}
