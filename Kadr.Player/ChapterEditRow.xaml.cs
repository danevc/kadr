using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kadr;

public partial class ChapterEditRow : UserControl
{
    private Chapter chapter;
    private readonly KadrPlayer owner;
    private Point? dragOrigin;
    private TimeSpan? dragTime;
    private string? timeBeforeDrag;

    internal ChapterEditRow(KadrPlayer owner, Chapter chapter)
    {
        this.owner = owner;
        this.chapter = chapter;
        InitializeComponent();
        UiText.Attach(Resources);
        NameBox.Text = chapter.Name;
        TimeBox.Text = FormatTime();
    }

    private string FormatTime() => KadrPlayer.Stamp(chapter.Start, true);

    internal bool HasTimeDraft => TimeBox is not null && TimeBox.Text.Trim() != FormatTime();

    internal bool CommitTime()
    {
        if (!HasTimeDraft) return true;
        if (!TimeSpan.TryParseExact(TimeBox.Text.Trim(),
                [@"h\:mm\:ss\.fff", @"hh\:mm\:ss\.fff", @"h\:mm\:ss", @"hh\:mm\:ss"],
                CultureInfo.InvariantCulture, out var time))
        {
            owner.SetStatus(UiText.Get("Введите время в формате 00:01:23.450.", "Enter the time in the format 00:01:23.450."));
            return false;
        }
        return SetTime(time);
    }

    private bool SetTime(TimeSpan time)
    {
        var replacement = chapter with { Start = time };
        if (!owner.ReplaceChapter(chapter, replacement)) return false;
        chapter = replacement;
        TimeBox.Text = FormatTime();
        owner.UpdateChapterSaveAvailability();
        return true;
    }

    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        var replacement = chapter with { Name = ((TextBox)sender).Text };
        if (owner.ReplaceChapter(chapter, replacement)) chapter = replacement;
    }

    private void TimeChanged(object sender, TextChangedEventArgs e) => owner.UpdateChapterSaveAvailability();

    private void TimeLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != NowButton && e.NewFocus != DeleteButton && dragOrigin is null)
            CommitTime();
    }

    private void TimeKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        CommitTime();
        e.Handled = true;
    }

    private void TimePressed(object sender, MouseButtonEventArgs e)
    {
        if (!TimeBox.CaptureMouse()) return;
        TimeBox.Focus();
        var point = e.GetPosition(TimeBox);
        dragOrigin = point;
        timeBeforeDrag = TimeBox.Text;
        if (e.ClickCount > 1) TimeBox.SelectAll();
        else TimeBox.Select(Math.Max(0, TimeBox.GetCharacterIndexFromPoint(point, true)), 0);
        e.Handled = true;
    }

    private void TimeMoved(object sender, MouseEventArgs e)
    {
        if (dragOrigin is not { } origin || !TimeBox.IsMouseCaptured) return;
        var delta = e.GetPosition(TimeBox).X - origin.X;
        if (dragTime is null && Math.Abs(delta) < SystemParameters.MinimumHorizontalDragDistance) return;
        const double millisecondsPerPixel = 25;
        var maximum = Math.Max(0, Math.Ceiling(owner.ChapterDuration.TotalMilliseconds) - 1);
        dragTime = TimeSpan.FromMilliseconds(Math.Clamp(
            Math.Round(chapter.Start.TotalMilliseconds + delta * millisecondsPerPixel), 0, maximum));
        TimeBox.Cursor = Cursors.SizeWE;
        TimeBox.Text = KadrPlayer.Stamp(dragTime.Value, true);
        e.Handled = true;
    }

    private void TimeReleased(object sender, MouseButtonEventArgs e)
    {
        if (dragOrigin is null) return;
        FinishDrag(apply: true);
        e.Handled = true;
    }

    private void TimeCaptureLost(object sender, MouseEventArgs e) => FinishDrag(apply: false);

    internal bool CancelTimeDrag()
    {
        if (dragOrigin is null) return false;
        FinishDrag(apply: false);
        return true;
    }

    private void FinishDrag(bool apply)
    {
        if (dragOrigin is null) return;
        var time = dragTime;
        dragOrigin = null;
        dragTime = null;
        TimeBox.Cursor = null;
        if (TimeBox.IsMouseCaptured) TimeBox.ReleaseMouseCapture();
        if (time is null) return;
        TimeBox.Text = timeBeforeDrag ?? FormatTime();
        if (apply && chapter.Start != time) SetTime(time.Value);
    }

    private void UseNow(object sender, RoutedEventArgs e) => SetTime(owner.ChapterPosition);
    private void Delete(object sender, RoutedEventArgs e) => owner.DeleteChapter(chapter);
}
