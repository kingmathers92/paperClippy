using System.Globalization;
using PaperClippy.Core.Todos;
using Xunit;
using static PaperClippy.Core.Tests.Support.Todos;

namespace PaperClippy.Core.Tests.Todos;

public class TodoTextTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    private static string Label(int? days, string? time = null) => TodoText.DueLabel(Make(1, dueInDays: days, time: time), Now, English);

    [Fact]
    public void DueDates_ReadNaturally()
    {
        Assert.Equal("", Label(null));
        Assert.Equal("Today", Label(0));
        Assert.Equal("Tomorrow", Label(1));
        Assert.Equal("Yesterday", Label(-1));
        Assert.Equal("Thursday", Label(2));   // 12 Nov 2026 is a Thursday
        Assert.Equal("Monday", Label(6));
        Assert.Equal("17 Nov 2026", Label(7));
        Assert.Equal("8 Nov 2026", Label(-2));
        Assert.Equal("10 Dec 2026", Label(30));
    }

    [Fact]
    public void TimedTasks_ShowThe24HourTime()
    {
        Assert.Equal("Today 17:30", Label(0, "17:30"));
        Assert.Equal("Tomorrow 09:05", Label(1, "09:05"));
        Assert.Equal("17 Nov 2026 00:00", Label(7, "00:00"));
    }

    [Fact]
    public void NotesPreview_IsTheFirstLine_ShortenedPolitely()
    {
        Assert.Equal("", TodoText.NotesPreview(null));
        Assert.Equal("", TodoText.NotesPreview("   \n  "));
        Assert.Equal("first", TodoText.NotesPreview("\n first \nsecond"));
        var preview = TodoText.NotesPreview(new string('a', 200), 20);
        Assert.Equal(20, preview.Length);
        Assert.EndsWith("…", preview);
    }

    [Fact]
    public void EmptyStates_ExplainThemselves()
    {
        Assert.Contains("first one", TodoText.EmptyMessage(TodoView.All, filtered: false, totalTasks: 0));
        Assert.Equal("Nothing to show.", TodoText.EmptyMessage(TodoView.All, filtered: false, totalTasks: 5));
        Assert.Contains("match", TodoText.EmptyMessage(TodoView.Today, filtered: true, totalTasks: 5));
        Assert.Contains("overdue", TodoText.EmptyMessage(TodoView.Overdue, false, 5).ToLowerInvariant());
        Assert.Contains("today", TodoText.EmptyMessage(TodoView.Today, false, 5).ToLowerInvariant());
        Assert.Contains("completed", TodoText.EmptyMessage(TodoView.Completed, false, 5).ToLowerInvariant());
        Assert.Contains("coming up", TodoText.EmptyMessage(TodoView.Upcoming, false, 5).ToLowerInvariant());
    }

    [Fact]
    public void Progress_IsTheCompletedShareOfEverything()
    {
        Assert.Equal("No tasks", TodoText.ProgressLabel(TodoSummary.Empty));
        Assert.Equal(0, TodoText.ProgressPercent(TodoSummary.Empty));

        var summary = new TodoSummary(Open: 5, Overdue: 0, DueToday: 0, Upcoming: 0, Completed: 3);
        Assert.Equal("3 of 8 done", TodoText.ProgressLabel(summary));
        Assert.Equal(37.5, TodoText.ProgressPercent(summary));
        Assert.Equal(100, TodoText.ProgressPercent(new TodoSummary(0, 0, 0, 0, 4)));
    }
}
