using PaperClippy.Core.Tests.Support;
using PaperClippy.Core.Todos;
using Xunit;
using static PaperClippy.Core.Tests.Support.Todos;

namespace PaperClippy.Core.Tests.Todos;

public class TodoValidationTests
{
    [Fact]
    public void ASimpleTitle_IsAllThatIsNeeded()
    {
        var result = new TodoDraft("Buy milk").Validate();
        Assert.True(result.IsValid);
        Assert.Equal(TodoPriority.Normal, result.Draft.Priority);
        Assert.Null(result.Draft.DueDate);
        Assert.Empty(result.Draft.Tags!);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public void ABlankTitle_IsRejected(string title)
    {
        var result = new TodoDraft(title).Validate();
        Assert.False(result.IsValid);
        Assert.Contains("title", result.ErrorFor("Title")!.ToLowerInvariant());
    }

    [Fact]
    public void Titles_AreTidied()
    {
        Assert.Equal("Call the bank today", new TodoDraft("  Call   the\nbank\ttoday  ").Validate().Draft.Title);
    }

    [Fact]
    public void TitleLength_IsLimited_ByRejectingNotTruncating()
    {
        Assert.True(new TodoDraft(new string('a', TodoDraft.MaxTitleLength)).Validate().IsValid);

        var tooLong = new TodoDraft(new string('a', TodoDraft.MaxTitleLength + 1)).Validate();
        Assert.False(tooLong.IsValid);
        Assert.Contains("too long", tooLong.ErrorFor("Title")!);
    }

    [Fact]
    public void NotesLength_IsLimited()
    {
        Assert.True(new TodoDraft("x", Notes: new string('n', TodoDraft.MaxNotesLength)).Validate().IsValid);
        Assert.False(new TodoDraft("x", Notes: new string('n', TodoDraft.MaxNotesLength + 1)).Validate().IsValid);
    }

    [Fact]
    public void ADueTime_NeedsADueDate()
    {
        var result = new TodoDraft("x", DueTime: new TimeOnly(9, 0)).Validate();
        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorFor("DueTime"));
        Assert.True(new TodoDraft("x", DueDate: Day(1), DueTime: new TimeOnly(9, 0)).Validate().IsValid);
    }

    [Fact]
    public void DueTimes_AreKeptToTheMinute()
    {
        var draft = new TodoDraft("x", DueDate: Day(1), DueTime: new TimeOnly(9, 30, 45, 123)).Validate().Draft;
        Assert.Equal(new TimeOnly(9, 30), draft.DueTime);
    }

    [Fact]
    public void AnUnknownPriority_IsRejected()
    {
        Assert.False(new TodoDraft("x", Priority: (TodoPriority)9).Validate().IsValid);
    }

    [Fact]
    public void Tags_AreNormalised()
    {
        var tags = new TodoDraft("x", Tags: ["  #Work ", "home", "WORK", "", "  ", "two   words"]).Validate().Draft.Tags!;
        Assert.True(tags.SequenceEqual(["Work", "home", "two words"]), string.Join("|", tags));
    }

    [Fact]
    public void TagParser_SplitsFreeText()
    {
        Assert.True(TagParser.Split("work, #Home;  errands\nwork").SequenceEqual(["work", "Home", "errands"]));
        Assert.Empty(TagParser.Split("   "));
        Assert.Empty(TagParser.Split(null));
        Assert.Equal("a, b", TagParser.Join(["a", "b"]));
    }

    [Fact]
    public void TagCountAndLength_AreLimited()
    {
        var many = Enumerable.Range(1, TodoDraft.MaxTags + 1).Select(i => $"t{i}").ToList();
        Assert.NotNull(new TodoDraft("x", Tags: many).Validate().ErrorFor("Tags"));
        Assert.True(new TodoDraft("x", Tags: many.Take(TodoDraft.MaxTags).ToList()).Validate().IsValid);

        var tooLong = new TodoDraft("x", Tags: [new string('t', TodoDraft.MaxTagLength + 1)]).Validate();
        Assert.Contains("longer than", tooLong.ErrorFor("Tags")!);
    }

    [Fact]
    public void SeveralProblems_AreAllReported()
    {
        var result = new TodoDraft("", Notes: new string('n', 5000), DueTime: new TimeOnly(1, 0)).Validate();
        Assert.True(result.Errors.Select(e => e.Field).OrderBy(f => f).SequenceEqual(["DueTime", "Notes", "Title"]));
    }

    [Fact]
    public void FromItem_RoundTripsEveryEditableField()
    {
        var item = Make(1, "Pay rent", dueInDays: 3, time: "09:30", priority: TodoPriority.High, tags: ["money"], notes: "online");
        var draft = TodoDraft.FromItem(item);
        Assert.Equal("Pay rent", draft.Title);
        Assert.Equal(TodoPriority.High, draft.Priority);
        Assert.Equal(Day(3), draft.DueDate);
        Assert.Equal(new TimeOnly(9, 30), draft.DueTime);
        Assert.True(draft.Tags!.SequenceEqual(["money"]));
        Assert.Equal("online", draft.Notes);
    }
}

public class TodoScheduleTests
{
    [Fact]
    public void ADateOnlyTask_IsOverdueOnlyOnceItsDayIsOver()
    {
        var task = Make(1, dueInDays: 0);
        Assert.False(TodoSchedule.IsOverdue(task, Now));
        Assert.False(TodoSchedule.IsOverdue(task, Now.Date.AddDays(1).AddSeconds(-1)), "still on time at 23:59:59");
        Assert.True(TodoSchedule.IsOverdue(task, Now.Date.AddDays(1)), "overdue from midnight");
        Assert.True(TodoSchedule.IsOverdue(Make(2, dueInDays: -1), Now));
    }

    [Fact]
    public void ATimedTask_IsOverdueOnceItsTimeHasPassed()
    {
        var task = Make(1, dueInDays: 0, time: "14:00");
        Assert.False(TodoSchedule.IsOverdue(task, Now), "not overdue at exactly 14:00:00");
        Assert.True(TodoSchedule.IsOverdue(task, Now.AddSeconds(1)));
        Assert.False(TodoSchedule.IsOverdue(Make(2, dueInDays: 0, time: "14:01"), Now));
    }

    [Fact]
    public void CompletedAndUndatedTasks_AreNeverOverdueTodayOrUpcoming()
    {
        var done = Make(1, dueInDays: -5, done: true);
        Assert.False(TodoSchedule.IsOverdue(done, Now) || TodoSchedule.IsDueToday(done, Now) || TodoSchedule.IsUpcoming(done, Now));
        Assert.Equal(DueStatus.Completed, TodoSchedule.GetStatus(done, Now));

        var undated = Make(2);
        Assert.False(TodoSchedule.IsOverdue(undated, Now) || TodoSchedule.IsDueToday(undated, Now) || TodoSchedule.IsUpcoming(undated, Now));
        Assert.Equal(DueStatus.None, TodoSchedule.GetStatus(undated, Now));
        Assert.Null(TodoSchedule.Deadline(undated));
        Assert.Null(TodoSchedule.TimeUntilDeadline(undated, Now));
    }

    [Fact]
    public void StatusCoversEveryCase()
    {
        Assert.Equal(DueStatus.Overdue, TodoSchedule.GetStatus(Make(1, dueInDays: -1), Now));
        Assert.Equal(DueStatus.DueToday, TodoSchedule.GetStatus(Make(2, dueInDays: 0), Now));
        Assert.Equal(DueStatus.Upcoming, TodoSchedule.GetStatus(Make(3, dueInDays: 2), Now));
        Assert.Equal(DueStatus.Overdue, TodoSchedule.GetStatus(Make(4, dueInDays: 0, time: "08:00"), Now));
        Assert.Equal(DueStatus.DueToday, TodoSchedule.GetStatus(Make(5, dueInDays: 0, time: "18:00"), Now));
    }

    [Fact]
    public void TimeUntilDeadline_IsNegativeOncePassed()
    {
        Assert.Equal(TimeSpan.FromHours(2), TodoSchedule.TimeUntilDeadline(Make(1, dueInDays: 0, time: "16:00"), Now));
        Assert.Equal(TimeSpan.FromHours(-1), TodoSchedule.TimeUntilDeadline(Make(2, dueInDays: 0, time: "13:00"), Now));
        Assert.Equal(TimeSpan.FromHours(10), TodoSchedule.TimeUntilDeadline(Make(3, dueInDays: 0), Now));
    }

    [Fact]
    public void Summarize_CountsEachBucket()
    {
        var summary = TodoSchedule.Summarize(
        [
            Make(1, dueInDays: -2), Make(2, dueInDays: 0), Make(3, dueInDays: 0, time: "09:00"),
            Make(4, dueInDays: 1), Make(5, dueInDays: 9), Make(6), Make(7, done: true, dueInDays: -1),
        ], Now);

        Assert.Equal(new TodoSummary(Open: 6, Overdue: 2, DueToday: 2, Upcoming: 2, Completed: 1), summary);
        Assert.Equal(TodoSummary.Empty, TodoSchedule.Summarize([], Now));
    }

    [Fact]
    public void NextTransition_IsMidnight_UnlessATimedTaskExpiresSooner()
    {
        Assert.Equal(Now.Date.AddDays(1), TodoSchedule.NextTransition([Make(1, dueInDays: 3)], Now));

        var soon = TodoSchedule.NextTransition([Make(1, dueInDays: 0, time: "16:30")], Now);
        Assert.Equal(new DateTime(2026, 11, 10, 16, 30, 1), soon);

        var earliest = TodoSchedule.NextTransition([Make(1, dueInDays: 0, time: "20:00"), Make(2, dueInDays: 0, time: "15:00")], Now);
        Assert.Equal(new DateTime(2026, 11, 10, 15, 0, 1), earliest);
    }

    [Fact]
    public void NextTransition_IgnoresFinishedAndAlreadyPastTasks()
    {
        var items = new[] { Make(1, dueInDays: 0, time: "16:30", done: true), Make(2, dueInDays: 0, time: "09:00"), Make(3, dueInDays: 0) };
        Assert.Equal(Now.Date.AddDays(1), TodoSchedule.NextTransition(items, Now));
    }
}

public class TodoFilterTests
{
    private static readonly TodoItem[] Fixture =
    [
        Make(1, "Overdue report", dueInDays: -2, priority: TodoPriority.Urgent, tags: ["work"]),
        Make(2, "Due today (no time)", dueInDays: 0, tags: ["home"]),
        Make(3, "Due today morning", dueInDays: 0, time: "08:00"),        // already past: overdue AND today
        Make(4, "Tomorrow", dueInDays: 1, priority: TodoPriority.Low, tags: ["Work", "errands"]),
        Make(5, "Next month", dueInDays: 30),
        Make(6, "Someday"),
        Make(7, "Finished", dueInDays: -1, done: true, tags: ["work"]),
    ];

    private static long[] Ids(TodoQuery query) => TodoFilter.Apply(Fixture, query, Now).Select(i => i.Id).OrderBy(i => i).ToArray();

    [Fact]
    public void Views_SelectTheRightTasks()
    {
        Assert.True(Ids(new TodoQuery(TodoView.All)).SequenceEqual([1L, 2, 3, 4, 5, 6, 7]));
        Assert.True(Ids(new TodoQuery(TodoView.Today)).SequenceEqual([2L, 3]));
        Assert.True(Ids(new TodoQuery(TodoView.Upcoming)).SequenceEqual([4L, 5]));
        Assert.True(Ids(new TodoQuery(TodoView.Overdue)).SequenceEqual([1L, 3]));
        Assert.True(Ids(new TodoQuery(TodoView.Completed)).SequenceEqual([7L]));
    }

    [Fact]
    public void Search_MatchesTitleNotesAndTags_IgnoringCase()
    {
        var items = new[]
        {
            Make(1, "Buy MILK"), Make(2, "Call mum", notes: "ask about milk recipe"), Make(3, "Stuff", tags: ["Dairy"]), Make(4, "Other"),
        };

        long[] Found(string text) => TodoFilter.Apply(items, new TodoQuery(Search: text), Now).Select(i => i.Id).OrderBy(i => i).ToArray();

        Assert.True(Found("milk").SequenceEqual([1L, 2]));
        Assert.True(Found("dairy").SequenceEqual([3L]));
        Assert.True(Found("ask recipe").SequenceEqual([2L]), "every word must match");
        Assert.Empty(Found("zebra"));
        Assert.Equal(4, Found("   ").Length);
    }

    [Fact]
    public void PriorityAndTagFilters_Work_AndCombine()
    {
        Assert.True(Ids(new TodoQuery(Priority: TodoPriority.Urgent)).SequenceEqual([1L]));
        Assert.True(Ids(new TodoQuery(Tag: "work")).SequenceEqual([1L, 4, 7]), "tag match ignores case");
        Assert.True(Ids(new TodoQuery(TodoView.Overdue, Tag: "work")).SequenceEqual([1L]));
        Assert.Empty(Ids(new TodoQuery(TodoView.Completed, Priority: TodoPriority.Urgent)));
    }

    private static long[] Order(TodoSort sort, params TodoItem[] items) => TodoFilter.Sort(items, sort).Select(i => i.Id).ToArray();

    [Fact]
    public void ManualSort_FollowsTheUsersOrder_WithStableTies()
    {
        var order = Order(TodoSort.Manual, Make(1, order: 30), Make(2, order: 10), Make(3, order: 20), Make(4, order: 20));
        Assert.True(order.SequenceEqual([2L, 3, 4, 1]));
    }

    [Fact]
    public void DueDateSort_PutsTimedTasksFirstOnADay_UndatedLast_AndBreaksTiesByPriority()
    {
        var order = Order(TodoSort.DueDate,
            Make(1),                                                           // no date
            Make(2, dueInDays: 1),                                             // tomorrow, no time
            Make(3, dueInDays: 1, time: "09:00"),                              // tomorrow morning
            Make(4, dueInDays: 0, priority: TodoPriority.Low),                 // today
            Make(5, dueInDays: 0, priority: TodoPriority.Urgent),              // today, more important
            Make(6, dueInDays: -3));                                           // long ago

        Assert.True(order.SequenceEqual([6L, 5, 4, 3, 2, 1]), string.Join(",", order));
    }

    [Fact]
    public void PrioritySort_PutsUrgentFirst_ThenSoonestDue()
    {
        var order = Order(TodoSort.Priority,
            Make(1, priority: TodoPriority.Low), Make(2, priority: TodoPriority.Urgent, dueInDays: 5),
            Make(3, priority: TodoPriority.Urgent, dueInDays: 1), Make(4, priority: TodoPriority.High));

        Assert.True(order.SequenceEqual([3L, 2, 4, 1]));
    }

    [Fact]
    public void CreatedSort_ShowsNewestFirst()
    {
        var order = Order(TodoSort.Created, Make(1, createdMinutesAgo: 30), Make(2, createdMinutesAgo: 5), Make(3, createdMinutesAgo: 60));
        Assert.True(order.SequenceEqual([2L, 1, 3]));
    }

    [Fact]
    public void CompletedTasks_AlwaysSinkToTheBottom_WhateverTheSort()
    {
        foreach (var sort in Enum.GetValues<TodoSort>())
        {
            var order = Order(sort, Make(1, done: true, order: 1, priority: TodoPriority.Urgent, dueInDays: -9), Make(2, order: 2), Make(3, order: 3));
            Assert.Equal(1, order[^1]);
        }
    }

    [Fact]
    public void SortingIsRepeatable_RegardlessOfInputOrder()
    {
        var items = Enumerable.Range(1, 20).Select(i => Make(i, dueInDays: i % 3, priority: (TodoPriority)(i % 4), order: i % 5)).ToList();
        var a = TodoFilter.Sort(items, TodoSort.DueDate).Select(i => i.Id).ToList();
        var b = TodoFilter.Sort(Enumerable.Reverse(items), TodoSort.DueDate).Select(i => i.Id).ToList();
        Assert.True(a.SequenceEqual(b));
    }
}

public class TodoOrderingTests
{
    private static readonly TodoItem[] All = [Make(1), Make(2), Make(3), Make(4), Make(5)];

    [Fact]
    public void MovingDown_SwapsWithTheNextTask()
    {
        var order = TodoOrdering.SwapWithNeighbour(All, All, 2, +1);
        Assert.True(order!.SequenceEqual([1L, 3, 2, 4, 5]));
    }

    [Fact]
    public void MovingUp_SwapsWithThePreviousTask()
    {
        Assert.True(TodoOrdering.SwapWithNeighbour(All, All, 4, -1)!.SequenceEqual([1L, 2, 4, 3, 5]));
    }

    [Fact]
    public void TheEnds_CannotMoveFurther()
    {
        Assert.Null(TodoOrdering.SwapWithNeighbour(All, All, 1, -1));
        Assert.Null(TodoOrdering.SwapWithNeighbour(All, All, 5, +1));
        Assert.Null(TodoOrdering.SwapWithNeighbour(All, All, 99, +1));
        Assert.Null(TodoOrdering.SwapWithNeighbour(All, All, 3, 0));
    }

    [Fact]
    public void WhenFiltered_HiddenTasksKeepTheirPlaces()
    {
        // Only 1, 3 and 5 are visible (say, a tag filter). Moving 3 up swaps it with 1, and 2 and 4 stay put.
        var visible = new[] { All[0], All[2], All[4] };
        var order = TodoOrdering.SwapWithNeighbour(All, visible, 3, -1);
        Assert.True(order!.SequenceEqual([3L, 2, 1, 4, 5]));
    }

    [Fact]
    public void OpenAndCompletedTasks_CannotBeSwapped()
    {
        var mixed = new[] { Make(1), Make(2), Make(3, done: true) };
        Assert.Null(TodoOrdering.SwapWithNeighbour(mixed, mixed, 2, +1));
        Assert.NotNull(TodoOrdering.SwapWithNeighbour(mixed, mixed, 1, +1));
    }
}
