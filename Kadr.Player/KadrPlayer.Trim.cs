using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Kadr;

public partial class KadrPlayer
{
    private TrimSelection? trim;
    private CancellationTokenSource? trimWork;
    private Task trimPreparation = Task.CompletedTask;
    private bool restoreSidebarAfterTrim, resumeAfterTrimSeek;
    private double handleOffset;

    private void UpdateTrimButton()
    {
        TrimButton.IsEnabled = ready && !saving && !editing && MediaFiles.CanTrim(info);
        TrimButton.ToolTip = editing
            ? UiText.Get("Сначала закройте редактор таймкодов", "Close the chapter editor first")
            : info is not null && !MediaFiles.CanTrim(info)
                ? UiText.Get("Обрезка недоступна для этого файла", "Trimming is unavailable for this file")
                : UiText.Get("Обрезать видео", "Trim video");
        TrimButton.Opacity = TrimButton.IsEnabled ? 1 : .45;
    }

    private void TrimClicked(object sender, RoutedEventArgs e)
    {
        if (!TrimButton.IsEnabled || trim is not null || info is null) return;
        videoClickTimer.Stop();
        SetPlaying(false);
        HidePreview();
        restoreSidebarAfterTrim = sidebarOpen;
        SetSidebar(false);
        trim = new TrimSelection(duration, info.Info.Timing);
        SetTrimMode(true);
        TrimRail.IsEnabled = false;
        SetTrimStatus(UiText.Get("Ищем границы кадров…", "Finding frame boundaries…"));
        DrawTrim();
        TrimPanel.Opacity = 0;
        Fade(TrimPanel, 1);
        trimWork = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        trimPreparation = PrepareTrim(info, trim, trimWork.Token);
    }

    private async Task PrepareTrim(ChapterDocument source, TrimSelection selection, CancellationToken token)
    {
        try
        {
            var (starts, ends) = await MediaFiles.ReadCutPoints(source, token);
            token.ThrowIfCancellationRequested();
            selection.SetCutPoints(starts, ends, keyframesOnly: !MediaFiles.UsesTrimEditLists(source));
            TrimRail.IsEnabled = true;
            TrimStartHandle.IsEnabled = selection.CanMoveStart;
            TrimStartHandle.Opacity = selection.CanMoveStart ? 1 : .5;
            TrimStartHandle.ToolTip = selection.SnapsToKeyframes
                ? UiText.Get("Начало по ключевым кадрам", "Start at a keyframe")
                : UiText.Get("Начало фрагмента", "Start of clip");
            SetTrimStatus(selection.CanMoveStart || !selection.SnapsToKeyframes ? null : UiText.Get(
                "В этом файле один ключевой кадр. Можно обрезать только конец.",
                "This file has one keyframe. Only the end can be trimmed."));
            await FillFilmstrip(source.Path, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested) SetTrimStatus(ErrorText(error));
        }
    }

    private async Task FillFilmstrip(string file, CancellationToken token)
    {
        var count = Math.Clamp((int)Math.Round(Stage.ActualWidth / 80), 6, 20);
        var images = new Image[count];
        for (var i = 0; i < count; i++)
        {
            images[i] = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, LayoutTransform = PreviewImage.LayoutTransform };
            TrimFilmstrip.Children.Add(new Border { ClipToBounds = true, Child = images[i] });
        }
        // Use the existing seek-based thumbnail reader, with only two readers active at a time.
        await Task.WhenAll(Fill(0), Fill(1));

        async Task Fill(int offset)
        {
            for (int i = offset; i < count; i += 2)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var image = await VideoPreview.Frame(file, duration * ((i + .5) / count), 192, token);
                    token.ThrowIfCancellationRequested();
                    images[i].Source = image;
                    Fade(images[i], 1, duration: ControlsFade);
                }
                catch (Exception error) when (error is System.IO.IOException or NotSupportedException)
                {
                    // A missing thumbnail must not block previewing the actual video.
                }
            }
        }
    }

    private void SetTrimMode(bool enabled)
    {
        TrimPanel.Visibility = TrimActions.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Timeline.Visibility = PanelButton.Visibility = TrimButton.Visibility = RotateButton.Visibility =
            enabled ? Visibility.Collapsed : Visibility.Visible;
        UpdateEditorAvailability();
        ShowControls();
    }

    private void SetTrimStatus(string? text)
    {
        TrimStatus.Text = text ?? "";
        TrimStatus.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StopTrimWork()
    {
        trimWork?.Cancel();
        trimWork?.Dispose();
        trimWork = null;
    }

    private void LeaveTrim()
    {
        if (trim is null) return;
        StopTrimWork();
        trim = null;
        TrimTrack.ReleaseMouseCapture();
        TrimFilmstrip.Children.Clear();
        TrimPanel.BeginAnimation(OpacityProperty, null);
        TrimPanel.Opacity = 0;
        SetTrimStatus(null);
        SetTrimMode(false);
        SetSidebar(restoreSidebarAfterTrim && !fullscreen);
        DrawTimeline();
    }

    private void CancelTrimClicked(object sender, RoutedEventArgs e) => CancelTrim();

    private void CancelTrim()
    {
        if (saving || trim is null) return;
        var current = Position;
        playback?.SetEnd(null);
        LeaveTrim();
        Seek(current);
    }

    private void TrimTrackResized(object sender, SizeChangedEventArgs e) => DrawTrim();

    private void DrawTrim()
    {
        if (trim is null || duration <= TimeSpan.Zero) return;
        var width = TrimTrack.ActualWidth;
        var left = width * (trim.Start / duration);
        var right = width * (trim.End / duration);
        TrimShadeLeft.Width = left;
        TrimShadeRight.Width = width - right;
        TrimOutline.Margin = TrimStartHandle.Margin = new Thickness(left, 0, 0, 0);
        TrimEndHandle.Margin = new Thickness(0, 0, width - right, 0);
        TrimOutline.Width = right - left;
        TrimStartText.Text = Stamp(trim.Start, true);
        TrimEndText.Text = Stamp(trim.End, true);
        TrimLengthText.Text = Stamp(trim.Length, true);
        SaveTrimButton.IsEnabled = ready && !saving && trim.Changed;
        DrawTrimPlayhead(Position);
    }

    private void DrawTrimPlayhead(TimeSpan position)
    {
        if (trim is null) return;
        TrimPlayheadOffset.X = TrimTrack.ActualWidth * (trim.Clamp(position) / duration) - TrimPlayhead.Width / 2;
    }

    private TimeSpan TrimTimeAt(double x) =>
        duration * Math.Clamp(x / Math.Max(1, TrimTrack.ActualWidth), 0, 1);

    private void TrimDragStarted(object sender, DragStartedEventArgs e)
    {
        if (trim is null || saving) return;
        SetPlaying(false);
        var edge = sender == TrimStartHandle ? trim.Start : trim.End;
        handleOffset = Mouse.GetPosition(TrimTrack).X - TrimTrack.ActualWidth * (edge / duration);
        Seek(edge);
    }

    private void TrimDragged(object sender, DragDeltaEventArgs e)
    {
        if (trim is null || saving) return;
        var left = sender == TrimStartHandle;
        MoveTrimHandle(left, TrimTimeAt(Mouse.GetPosition(TrimTrack).X - handleOffset));
    }

    private void MoveTrimHandle(bool left, TimeSpan at)
    {
        if (trim is null || saving) return;
        var previous = left ? trim.Start : trim.End;
        var edge = trim.Move(left, at);
        if (edge == previous) return;
        if (!left) playback?.SetEnd(edge);
        Seek(edge);
        DrawTrim();
    }

    private void TrimDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (trim is null || saving) return;
        Seek(sender == TrimStartHandle ? trim.Start : trim.End);
    }

    private void TrimTrackPressed(object sender, MouseButtonEventArgs e)
    {
        if (trim is null || !ready || saving || !TrimTrack.CaptureMouse()) return;
        resumeAfterTrimSeek = playing;
        SetPlaying(false);
        Seek(TrimTimeAt(e.GetPosition(TrimTrack).X));
        e.Handled = true;
    }

    private void TrimTrackMoved(object sender, MouseEventArgs e)
    {
        if (TrimTrack.IsMouseCaptured) Seek(TrimTimeAt(e.GetPosition(TrimTrack).X));
    }

    private void TrimTrackReleased(object sender, MouseButtonEventArgs e)
    {
        if (!TrimTrack.IsMouseCaptured) return;
        TrimTrack.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void TrimTrackCaptureLost(object sender, MouseEventArgs e)
    {
        if (resumeAfterTrimSeek && trim is not null && Position < trim.End) SetPlaying(true);
        resumeAfterTrimSeek = false;
    }

    private async void SaveTrimClicked(object sender, RoutedEventArgs e) => await SaveTrim();

    private async Task SaveTrim()
    {
        if (trim is not { Changed: true } selection || !ready || saving || info is null || path is null) return;
        var source = info;
        var start = selection.Start;
        var end = selection.End;
        var wasPlaying = playing;
        SetPlaying(false);
        var dialog = new UnsavedChaptersWindow(Window.GetWindow(this), confirmWrite: true, heading: "ConfirmTrim");
        var range = $"{Stamp(start, true)} – {Stamp(end, true)}";
        var file = System.IO.Path.GetFileName(source.Path);
        dialog.Question.Text = UiText.Get(
            $"В «{file}» сохранится фрагмент {range}. Восстановить исходную версию в плеере будет нельзя.",
            $"The clip {range} will replace “{file}”. This cannot be undone in the player.");
        dialog.Question.Visibility = Visibility.Visible;
        dialog.SaveChoice.SetResourceReference(ContentControl.ContentProperty, "ReplaceVideo");
        dialog.ShowDialog();
        // The embedding host can switch files while the dialog is open.
        if (lifetime.IsCancellationRequested || saving || !ready || info != source || trim != selection ||
            selection.Start != start || selection.End != end) return;
        if (dialog.Choice != MessageBoxResult.Yes)
        {
            if (wasPlaying) SetPlaying(true);
            return;
        }

        pendingPosition = Position;
        resumePlaying = false;
        saving = true;
        ready = false;
        StopTrimWork();
        ClosePlayback(keepPicture: true);
        TrimRail.IsEnabled = CancelTrimButton.IsEnabled = SaveTrimButton.IsEnabled = false;
        SetTrimStatus(UiText.Get("Сохраняем фрагмент…", "Saving clip…"));
        using var language = MediaText.Use(settings.Language);
        try
        {
            await trimPreparation;
            info = await MediaFiles.Trim(source, start, end, duration, lifetime.Token);
            rotationFileVersion = info.Info.Version;
            chapters.Clear();
            chapters.AddRange(info.Chapters);
            active = deleted = null;
            previews.Clear();
            displayedSecond = -1;
            pausedPosition = pendingPosition = TimeSpan.Zero;
            resumePlaying = true;
            if (settings.RememberPosition) PlaybackPositions.Remember(path, TimeSpan.Zero);
            LeaveTrim();
            RefreshRows();
            SourceChanged?.Invoke();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            SetTrimStatus(UiText.Get("Не удалось сохранить фрагмент. ", "Could not save the clip. ") + ErrorText(error));
        }
        finally
        {
            saving = false;
            CancelTrimButton.IsEnabled = TrimRail.IsEnabled = true;
            if (!lifetime.IsCancellationRequested) StartPlayback(path);
        }
    }
}
