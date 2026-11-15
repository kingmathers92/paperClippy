using PaperClippy.Core.Tests.Support;
using PaperClippy.Core.Todos;
using Xunit;
using static PaperClippy.Core.Tests.Support.Todos;

namespace PaperClippy.Core.Tests.Todos;

public class TodoServiceTests
{
    private sealed class Rig
    {
        public Rig(TimeZoneInfo? zone = null)
        {
            Time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 10, 14, 0, 0, TimeSpan.Zero), zone);
            Repository = new InMemoryTodoRepository();
            Service = new TodoService(Repository, Time);
            Service.Changed += c => Changes.Add(c);
        }

        public ManualTimeProvider Time { get; }
        public InMemoryTodoRepository Repository { get; }
        public TodoService Service { get; }
        public List<TodoChange> Changes { get; } = [];
    }

    [Fact]
    public async Task CreatingATask_SavesItNormalised_StampsTheClock_AndAnnouncesIt()
    {
        var rig = new Rig();
        var item = await rig.Service.CreateAsync(new TodoDraft("  Buy   milk ", Priority: TodoPriority.High, DueDate: Day(1), Tags: ["#Home", "home"]));

        Assert.Equal("Buy milk", item.Title);
        Assert.True(item.Tags.SequenceEqual(["Home"]));
        Assert.Equal(TodoPriority.High, item.Priority);
        Assert.False(item.IsCompleted);
        Assert.Null(item.CompletedUtc);
        Assert.Equal(rig.Time.GetUtcNow().UtcDateTime, item.CreatedUtc);
        Assert.Equal(item.CreatedUtc, item.UpdatedUtc);
        Assert.Equal(TodoChangeKind.Created, rig.Changes.Single().Kind);
        Assert.Equal(item.Id, rig.Changes.Single().Item!.Id);
        Assert.Equal(1, rig.Repository.Items.Count);
    }

    [Fact]
    public async Task AnInvalidTask_IsRejected_AndNothingIsSavedOrAnnounced()
    {
        var rig = new Rig();
        var error = await Assert.ThrowsAsync<TodoValidationException>(() => rig.Service.CreateAsync(new TodoDraft("   ")));

        Assert.Equal("Title", error.Errors.Single().Field);
        Assert.Empty(rig.Repository.Items);
        Assert.Empty(rig.Changes);
    }

    [Fact]
    public async Task NewTasks_GoToTheEndOfTheManualOrder()
    {
        var rig = new Rig();
        var a = await rig.Service.CreateAsync(new TodoDraft("a"));
        var b = await rig.Service.CreateAsync(new TodoDraft("b"));
        var c = await rig.Service.CreateAsync(new TodoDraft("c"));

        Assert.True(a.SortOrder < b.SortOrder && b.SortOrder < c.SortOrder);
        Assert.Equal(3, new[] { a.Id, b.Id, c.Id }.Distinct().Count());
    }

    [Fact]
    public async Task UpdatingATask_ChangesItsFields_ButNotItsIdentityOrCreationTime()
    {
        var rig = new Rig();
        var created = await rig.Service.CreateAsync(new TodoDraft("Draft"));
        rig.Time.Advance(TimeSpan.FromHours(3));

        var updated = await rig.Service.UpdateAsync(created.Id, new TodoDraft("Final", "notes", TodoPriority.Urgent, Day(2), new TimeOnly(17, 0), ["x"]));

        Assert.Equal(created.Id, updated.Id);
        Assert.Equal("Final", updated.Title);
        Assert.Equal("notes", updated.Notes);
        Assert.Equal(TodoPriority.Urgent, updated.Priority);
        Assert.Equal(Day(2), updated.DueDate);
        Assert.Equal(new TimeOnly(17, 0), updated.DueTime);
        Assert.Equal(created.CreatedUtc, updated.CreatedUtc);
        Assert.Equal(created.UpdatedUtc.AddHours(3), updated.UpdatedUtc);
        Assert.Equal(1, rig.Repository.Items.Count);
        Assert.Equal(TodoChangeKind.Updated, rig.Changes.Last().Kind);
    }

    [Fact]
    public async Task UpdatingWithBadInput_OrAMissingTask_Fails_AndLeavesTheTaskAlone()
    {
        var rig = new Rig();
        var created = await rig.Service.CreateAsync(new TodoDraft("Keep me"));

        await Assert.ThrowsAsync<TodoValidationException>(() => rig.Service.UpdateAsync(created.Id, new TodoDraft("")));
        await Assert.ThrowsAsync<TodoNotFoundException>(() => rig.Service.UpdateAsync(999, new TodoDraft("Ghost")));

        Assert.Equal("Keep me", rig.Repository.Items.Single().Title);
        Assert.Equal(1, rig.Changes.Count);
    }

    [Fact]
    public async Task CompletingAndReopening_StampsAndClearsTheCompletionTime()
    {
        var rig = new Rig();
        var task = await rig.Service.CreateAsync(new TodoDraft("Do it"));
        rig.Time.Advance(TimeSpan.FromMinutes(45));

        var done = await rig.Service.SetCompletedAsync(task.Id, true);
        Assert.True(done.IsCompleted);
        Assert.Equal(rig.Time.GetUtcNow().UtcDateTime, done.CompletedUtc);
        Assert.Equal(TodoChangeKind.Completed, rig.Changes.Last().Kind);

        var reopened = await rig.Service.SetCompletedAsync(task.Id, false);
        Assert.False(reopened.IsCompleted);
        Assert.Null(reopened.CompletedUtc);
        Assert.Equal(TodoChangeKind.Reopened, rig.Changes.Last().Kind);
    }

    [Fact]
    public async Task CompletingTwice_DoesNothingTheSecondTime()
    {
        var rig = new Rig();
        var task = await rig.Service.CreateAsync(new TodoDraft("Do it"));
        var first = await rig.Service.SetCompletedAsync(task.Id, true);
        rig.Time.Advance(TimeSpan.FromHours(1));
        var second = await rig.Service.SetCompletedAsync(task.Id, true);

        Assert.Equal(first.CompletedUtc, second.CompletedUtc);
        Assert.Equal(2, rig.Changes.Count); // created + one completion
        await Assert.ThrowsAsync<TodoNotFoundException>(() => rig.Service.SetCompletedAsync(404, true));
    }

    [Fact]
    public async Task DeletingATask_RemovesIt_ExactlyOnce()
    {
        var rig = new Rig();
        var a = await rig.Service.CreateAsync(new TodoDraft("a"));
        var b = await rig.Service.CreateAsync(new TodoDraft("b"));

        await rig.Service.DeleteAsync(a.Id);

        Assert.Equal(b.Id, rig.Repository.Items.Single().Id);
        Assert.Equal(TodoChangeKind.Deleted, rig.Changes.Last().Kind);
        Assert.Equal(a.Id, rig.Changes.Last().Id);
        await Assert.ThrowsAsync<TodoNotFoundException>(() => rig.Service.DeleteAsync(a.Id));
    }

    [Fact]
    public async Task Reordering_IsPersisted_AndAnnounced()
    {
        var rig = new Rig();
        var a = await rig.Service.CreateAsync(new TodoDraft("a"));
        var b = await rig.Service.CreateAsync(new TodoDraft("b"));
        var c = await rig.Service.CreateAsync(new TodoDraft("c"));

        await rig.Service.ReorderAsync([c.Id, a.Id, b.Id]);

        var order = (await rig.Service.GetAllAsync()).Select(i => i.Title).ToArray();
        Assert.True(order.SequenceEqual(["c", "a", "b"]));
        Assert.Equal(TodoChangeKind.Reordered, rig.Changes.Last().Kind);
    }

    [Fact]
    public async Task Queries_UseTheUsersLocalClock_NotUtc()
    {
        // 22:30 UTC on the 10th is 00:30 on the 11th in UTC+2: a task due "the 11th" is due TODAY.
        var plusTwo = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test", "test");
        var rig = new Rig(plusTwo);
        rig.Time.Advance(TimeSpan.FromHours(8.5));
        Assert.Equal(new DateTime(2026, 11, 11, 0, 30, 0), rig.Service.LocalNow);

        await rig.Service.CreateAsync(new TodoDraft("Due on the 11th", DueDate: new DateOnly(2026, 11, 11)));
        await rig.Service.CreateAsync(new TodoDraft("Due on the 10th", DueDate: new DateOnly(2026, 11, 10)));

        var today = await rig.Service.QueryAsync(new TodoQuery(TodoView.Today));
        var overdue = await rig.Service.QueryAsync(new TodoQuery(TodoView.Overdue));

        Assert.Equal("Due on the 11th", today.Single().Title);
        Assert.Equal("Due on the 10th", overdue.Single().Title);
    }

    [Fact]
    public async Task Summary_AndTags_ReflectTheStore()
    {
        var rig = new Rig();
        await rig.Service.CreateAsync(new TodoDraft("a", DueDate: Day(-1), Tags: ["Work", "urgent"]));
        await rig.Service.CreateAsync(new TodoDraft("b", DueDate: Day(0), Tags: ["work", "Home"]));
        var c = await rig.Service.CreateAsync(new TodoDraft("c"));
        await rig.Service.SetCompletedAsync(c.Id, true);

        var summary = await rig.Service.GetSummaryAsync();
        Assert.Equal(new TodoSummary(Open: 2, Overdue: 1, DueToday: 1, Upcoming: 0, Completed: 1), summary);

        var tags = await rig.Service.GetTagsAsync();
        Assert.True(tags.SequenceEqual(["Home", "urgent", "Work"]), string.Join("|", tags));
    }

    [Fact]
    public async Task AStorageFailure_Surfaces_AndAnnouncesNothing()
    {
        var rig = new Rig();
        rig.Repository.FailWith = new TodoStorageException("disk is full");

        var error = await Assert.ThrowsAsync<TodoStorageException>(() => rig.Service.CreateAsync(new TodoDraft("x")));
        Assert.Equal("disk is full", error.Message);
        Assert.Empty(rig.Changes);

        await Assert.ThrowsAsync<TodoStorageException>(() => rig.Service.QueryAsync(new TodoQuery()));
        await Assert.ThrowsAsync<TodoStorageException>(() => rig.Service.GetSummaryAsync());
    }

    [Fact]
    public async Task ABrokenSubscriber_DoesNotBreakTheOperation_AndIsReported()
    {
        var rig = new Rig();
        var reported = new List<Exception>();
        rig.Service.HandlerFailed = reported.Add;
        rig.Service.Changed += _ => throw new InvalidOperationException("boom");
        var laterSubscriberSawIt = false;
        rig.Service.Changed += _ => laterSubscriberSawIt = true;

        var item = await rig.Service.CreateAsync(new TodoDraft("x"));

        Assert.NotNull(item);
        Assert.Equal("boom", reported.Single().Message);
        Assert.True(laterSubscriberSawIt, "one bad subscriber must not silence the others");
    }

    [Fact]
    public async Task ManyTasks_CanBeCreatedConcurrentlyWithoutLosingAny()
    {
        var rig = new Rig();
        await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => rig.Service.CreateAsync(new TodoDraft($"task {i}")))));

        var all = await rig.Service.GetAllAsync();
        Assert.Equal(50, all.Count);
        Assert.Equal(50, all.Select(t => t.Id).Distinct().Count());
    }
}

public class TodoPreferencesTests
{
    [Fact]
    public async Task Preferences_RoundTrip_AsReadableJson()
    {
        var store = new InMemorySettingsStore();
        var repo = new TodoPreferencesRepository(store);

        await repo.SavePreferencesAsync(new TodoUiPreferences(TodoView.Overdue, TodoSort.DueDate));

        Assert.Contains("\"Overdue\"", store.GetRaw(TodoPreferencesRepository.PreferencesKey)!);
        Assert.Equal(new TodoUiPreferences(TodoView.Overdue, TodoSort.DueDate), await new TodoPreferencesRepository(store).LoadPreferencesAsync());
    }

    [Fact]
    public async Task MissingOrDamagedPreferences_FallBackToDefaults()
    {
        var store = new InMemorySettingsStore();
        var repo = new TodoPreferencesRepository(store);
        Assert.Equal(new TodoUiPreferences(), await repo.LoadPreferencesAsync());

        store.PutRaw(TodoPreferencesRepository.PreferencesKey, """{"Sort":"Sideways"}""");
        Assert.Equal(new TodoUiPreferences(), await repo.LoadPreferencesAsync());

        store.PutRaw(TodoPreferencesRepository.PreferencesKey, "{{{");
        Assert.Equal(new TodoUiPreferences(), await repo.LoadPreferencesAsync());
    }

    [Fact]
    public async Task WindowPlacement_RoundTrips_AndIsSanitised()
    {
        var store = new InMemorySettingsStore();
        var repo = new TodoPreferencesRepository(store);

        await repo.SaveWindowAsync(new TodoWindowPlacement(-1200, 80, 900, 640));
        Assert.Equal(new TodoWindowPlacement(-1200, 80, 900, 640), await repo.LoadWindowAsync());

        store.PutRaw(TodoPreferencesRepository.WindowKey, """{"X":10,"Y":null,"Width":5,"Height":99999999}""");
        var odd = await repo.LoadWindowAsync();
        Assert.Null(odd.X);
        Assert.Null(odd.Y);
        Assert.Equal(TodoWindowPlacement.MinWidth, odd.Width);
        Assert.Equal(TodoWindowPlacement.MaxSize, odd.Height);
    }
}
