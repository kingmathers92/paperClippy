using Microsoft.Data.Sqlite;
using PaperClippy.Core.Todos;
using PaperClippy.Infrastructure.Persistence;
using PaperClippy.Infrastructure.Tests.Support;
using Xunit;

namespace PaperClippy.Infrastructure.Tests.Persistence;

public class SqliteTodoRepositoryTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 14, 0, 0, DateTimeKind.Utc);

    private static async Task<(TempDatabase Temp, SqliteDatabase Db, SqliteTodoRepository Repo)> CreateAsync()
    {
        var temp = new TempDatabase();
        var db = temp.Open();
        await db.InitializeAsync();
        return (temp, db, new SqliteTodoRepository(db));
    }

    private static TodoDraft Full() => new("Pay the rent", "Online banking, reference 42", TodoPriority.Urgent,
        new DateOnly(2026, 11, 12), new TimeOnly(9, 30), ["money", "Home"]);

    [Fact]
    public async Task ATask_RoundTripsEveryField()
    {
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            var added = await repo.AddAsync(Full(), Now);
            var loaded = await repo.GetAsync(added.Id);

            Assert.NotNull(loaded);
            Assert.Equal("Pay the rent", loaded!.Title);
            Assert.Equal("Online banking, reference 42", loaded.Notes);
            Assert.False(loaded.IsCompleted);
            Assert.Equal(TodoPriority.Urgent, loaded.Priority);
            Assert.Equal(new DateOnly(2026, 11, 12), loaded.DueDate);
            Assert.Equal(new TimeOnly(9, 30), loaded.DueTime);
            Assert.True(loaded.Tags.SequenceEqual(["Home", "money"]), "tags come back as a case-insensitively sorted set");
            Assert.Equal(Now, loaded.CreatedUtc);
            Assert.Equal(Now, loaded.UpdatedUtc);
            Assert.Equal(DateTimeKind.Utc, loaded.CreatedUtc.Kind);
            Assert.Null(loaded.CompletedUtc);
            Assert.Equal(added, loaded with { Tags = added.Tags } with { });
        }
    }

    [Fact]
    public async Task OptionalFields_CanBeAbsent()
    {
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            var added = await repo.AddAsync(new TodoDraft("Just a title"), Now);
            Assert.Null(added.DueDate);
            Assert.Null(added.DueTime);
            Assert.Empty(added.Tags);
            Assert.Equal(string.Empty, added.Notes);
            Assert.Equal(TodoPriority.Normal, added.Priority);
        }
    }

    [Fact]
    public async Task UnicodeAndAwkwardText_IsStoredLiterally_AndInjectionDoesNothing()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            const string title = "Café ☕ 🎉 'quoted' \"double\" ; DROP TABLE todos; --";
            const string notes = "line one\nline two\ttabbed % _ \\ 日本語";
            var added = await repo.AddAsync(new TodoDraft(title, notes, Tags: ["日本", "o'brien"]), Now);

            var loaded = (await repo.GetAsync(added.Id))!;
            Assert.Equal(title, loaded.Title);
            Assert.Equal(notes, loaded.Notes);
            Assert.True(loaded.Tags.SequenceEqual(["o'brien", "日本"]));
            Assert.Equal(1L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todos"));
        }
    }

    [Fact]
    public async Task Tasks_SurviveARestart_InOrder()
    {
        using var temp = new TempDatabase();
        var first = temp.Open();
        await first.InitializeAsync();
        var repo = new SqliteTodoRepository(first);
        await repo.AddAsync(new TodoDraft("one"), Now);
        await repo.AddAsync(new TodoDraft("two", Tags: ["x"]), Now);
        var three = await repo.AddAsync(new TodoDraft("three"), Now);
        await repo.SetCompletedAsync(three.Id, true, Now.AddHours(1));

        // A brand-new database object over the same file is what the next launch of the app sees.
        var second = temp.Open();
        await second.InitializeAsync();
        var all = await new SqliteTodoRepository(second).GetAllAsync();

        Assert.True(all.Select(t => t.Title).SequenceEqual(["one", "two", "three"]));
        Assert.True(all[1].Tags.SequenceEqual(["x"]));
        Assert.True(all[2].IsCompleted);
    }

    [Fact]
    public async Task Updating_ReplacesFieldsAndTags_AndKeepsIdentity()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            var added = await repo.AddAsync(new TodoDraft("old", "n", TodoPriority.Low, new DateOnly(2026, 1, 1), new TimeOnly(8, 0), ["a", "b"]), Now);

            var updated = await repo.UpdateAsync(added.Id, new TodoDraft("new", "", TodoPriority.High, null, null, ["b", "c"]), Now.AddMinutes(5));

            Assert.NotNull(updated);
            Assert.Equal(added.Id, updated!.Id);
            Assert.Equal("new", updated.Title);
            Assert.Equal(TodoPriority.High, updated.Priority);
            Assert.Null(updated.DueDate);
            Assert.Null(updated.DueTime);
            Assert.True(updated.Tags.SequenceEqual(["b", "c"]));
            Assert.Equal(Now, updated.CreatedUtc);
            Assert.Equal(Now.AddMinutes(5), updated.UpdatedUtc);
            Assert.Equal(added.SortOrder, updated.SortOrder);

            Assert.Equal(2L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todo_tags WHERE todo_id = $id", ("$id", added.Id)));
            Assert.Equal(1L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todos"));
        }
    }

    [Fact]
    public async Task UpdatingOrCompletingAMissingTask_ReturnsNull_AndChangesNothing()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            await repo.AddAsync(new TodoDraft("only"), Now);
            Assert.Null(await repo.UpdateAsync(999, new TodoDraft("ghost"), Now));
            Assert.Null(await repo.SetCompletedAsync(999, true, Now));
            Assert.Null(await repo.GetAsync(999));
            Assert.Equal(1L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todos"));
        }
    }

    [Fact]
    public async Task Completion_IsPersisted_StampedAndCleared()
    {
        using var temp = new TempDatabase();
        var db = temp.Open();
        await db.InitializeAsync();
        var repo = new SqliteTodoRepository(db);
        var task = await repo.AddAsync(new TodoDraft("finish"), Now);

        var done = await repo.SetCompletedAsync(task.Id, true, Now.AddHours(2));
        Assert.True(done!.IsCompleted);
        Assert.Equal(Now.AddHours(2), done.CompletedUtc);

        var restarted = temp.Open();
        await restarted.InitializeAsync();
        var reloaded = (await new SqliteTodoRepository(restarted).GetAsync(task.Id))!;
        Assert.True(reloaded.IsCompleted);
        Assert.Equal(Now.AddHours(2), reloaded.CompletedUtc);

        var reopened = await repo.SetCompletedAsync(task.Id, false, Now.AddHours(3));
        Assert.False(reopened!.IsCompleted);
        Assert.Null(reopened.CompletedUtc);
    }

    [Fact]
    public async Task Deleting_RemovesTheTaskAndItsTags_ForGood()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            var keep = await repo.AddAsync(new TodoDraft("keep", Tags: ["k"]), Now);
            var gone = await repo.AddAsync(new TodoDraft("gone", Tags: ["x", "y"]), Now);

            Assert.True(await repo.DeleteAsync(gone.Id));

            Assert.Null(await repo.GetAsync(gone.Id));
            Assert.Equal(0L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todo_tags WHERE todo_id = $id", ("$id", gone.Id)));
            Assert.Equal(1L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todo_tags"));
            Assert.Equal(keep.Id, (await repo.GetAllAsync()).Single().Id);
            Assert.False(await repo.DeleteAsync(gone.Id), "deleting twice reports that nothing was there");
        }
    }

    [Fact]
    public async Task Ids_AreNeverReused()
    {
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            var first = await repo.AddAsync(new TodoDraft("a"), Now);
            await repo.DeleteAsync(first.Id);
            var second = await repo.AddAsync(new TodoDraft("b"), Now);
            Assert.True(second.Id > first.Id);
        }
    }

    [Fact]
    public async Task ManualOrder_IsPersisted_AndNewTasksGoLast()
    {
        using var temp = new TempDatabase();
        var db = temp.Open();
        await db.InitializeAsync();
        var repo = new SqliteTodoRepository(db);
        var a = await repo.AddAsync(new TodoDraft("a"), Now);
        var b = await repo.AddAsync(new TodoDraft("b"), Now);
        var c = await repo.AddAsync(new TodoDraft("c"), Now);

        await repo.ReorderAsync([c.Id, a.Id, b.Id]);
        Assert.True((await repo.GetAllAsync()).Select(t => t.Title).SequenceEqual(["c", "a", "b"]));

        var d = await repo.AddAsync(new TodoDraft("d"), Now);
        Assert.Equal("d", (await repo.GetAllAsync()).Last().Title);
        Assert.True(d.SortOrder > (await repo.GetAllAsync()).Take(3).Max(t => t.SortOrder));

        var restarted = temp.Open();
        await restarted.InitializeAsync();
        Assert.True((await new SqliteTodoRepository(restarted).GetAllAsync()).Select(t => t.Title).SequenceEqual(["c", "a", "b", "d"]));
    }

    [Fact]
    public async Task Reordering_WithAPartialOrUnknownList_KeepsEverythingElseInPlace()
    {
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            var a = await repo.AddAsync(new TodoDraft("a"), Now);
            var b = await repo.AddAsync(new TodoDraft("b"), Now);
            var c = await repo.AddAsync(new TodoDraft("c"), Now);

            await repo.ReorderAsync([c.Id, 12345]); // c first; an id that doesn't exist is ignored; a then b keep their order

            Assert.True((await repo.GetAllAsync()).Select(t => t.Title).SequenceEqual(["c", "a", "b"]));
        }
    }

    [Fact]
    public async Task DueDatesAndTimes_RoundTripAtTheEdges()
    {
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            foreach (var (date, time) in new (DateOnly, TimeOnly?)[]
                     {
                         (new DateOnly(1999, 12, 31), new TimeOnly(23, 59)),
                         (new DateOnly(2026, 2, 28), new TimeOnly(0, 0)),
                         (new DateOnly(2100, 1, 1), null),
                         (DateOnly.MinValue, null),
                     })
            {
                var saved = await repo.AddAsync(new TodoDraft("d", DueDate: date, DueTime: time), Now);
                var loaded = (await repo.GetAsync(saved.Id))!;
                Assert.Equal(date, loaded.DueDate);
                Assert.Equal(time, loaded.DueTime);
            }
        }
    }

    [Fact]
    public async Task TheDatabase_RefusesInconsistentData_EvenIfCodeTriesToWriteIt()
    {
        var (temp, db, _) = await CreateAsync();
        using (temp)
        {
            const string head = "INSERT INTO todos (title, notes, is_completed, priority, due_date, due_time, created_utc, updated_utc, completed_utc, sort_order) VALUES ";
            var bad = new[]
            {
                head + "('x', '', 0, 9, NULL, NULL, 't', 't', NULL, 1)",            // priority out of range
                head + "('   ', '', 0, 1, NULL, NULL, 't', 't', NULL, 1)",          // blank title
                head + "('x', '', 1, 1, NULL, NULL, 't', 't', NULL, 1)",            // completed without a completion time
                head + "('x', '', 0, 1, NULL, NULL, 't', 't', 'now', 1)",           // completion time while open
                head + "('x', '', 0, 1, NULL, '09:00', 't', 't', NULL, 1)",         // due time without a due date
                head + "('x', '', 0, 1, 'tomorrow', NULL, 't', 't', NULL, 1)",      // not a date
                head + "('x', '', 7, 1, NULL, NULL, 't', 't', NULL, 1)",            // completed flag out of range
            };

            foreach (var sql in bad)
                await Assert.ThrowsAsync<SqliteException>(() => Raw.ExecAsync(db, sql));

            Assert.Equal(0L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todos"));
        }
    }

    [Fact]
    public async Task ATagCannotBeAttachedToANonexistentTask_AndDuplicateTagsAreRefused()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            await Assert.ThrowsAsync<SqliteException>(() => Raw.ExecAsync(db, "INSERT INTO todo_tags (todo_id, tag) VALUES (77, 'orphan')"));

            var task = await repo.AddAsync(new TodoDraft("t", Tags: ["Work"]), Now);
            await Assert.ThrowsAsync<SqliteException>(() => Raw.ExecAsync(db, $"INSERT INTO todo_tags (todo_id, tag) VALUES ({task.Id}, 'WORK')"));
        }
    }

    [Fact]
    public async Task ManyWritersAtOnce_NeverLoseOrDuplicateATask()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            var created = new System.Collections.Concurrent.ConcurrentBag<long>();
            await Task.WhenAll(Enumerable.Range(0, 12).Select(worker => Task.Run(async () =>
            {
                for (var i = 0; i < 6; i++)
                {
                    var item = await repo.AddAsync(new TodoDraft($"w{worker}-{i}", Tags: [$"t{worker}"]), Now);
                    created.Add(item.Id);
                }
            })));

            var all = await repo.GetAllAsync();
            Assert.Equal(72, all.Count);
            Assert.Equal(72, created.Distinct().Count());
            Assert.Equal(72, all.Select(t => t.SortOrder).Distinct().Count());
            Assert.Equal(72L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todo_tags"));
        }
    }

    [Fact]
    public async Task ConcurrentReordersAndAdds_NeverFail_AndNeverCorruptTheOrder()
    {
        // ReorderAsync reads and then writes. If its transaction only began lazily, a writer committing in between
        // would make it fail with "database is locked"; taking the write lock up front makes them queue instead.
        var (temp, _, repo) = await CreateAsync();
        using (temp)
        {
            var ids = new List<long>();
            for (var i = 0; i < 15; i++)
                ids.Add((await repo.AddAsync(new TodoDraft($"seed {i}"), Now)).Id);

            var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();
            await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
            {
                var random = new Random(worker);
                for (var i = 0; i < 12; i++)
                {
                    try
                    {
                        if (worker % 2 == 0)
                            await repo.ReorderAsync(ids.OrderBy(_ => random.Next()).ToList());
                        else
                            await repo.AddAsync(new TodoDraft($"w{worker}-{i}"), Now);
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                    }
                }
            })));

            Assert.True(errors.IsEmpty, $"{errors.Count} operations failed, e.g. {errors.FirstOrDefault()?.Message}");
            var all = await repo.GetAllAsync();
            Assert.Equal(15 + 4 * 12, all.Count);
            Assert.Equal(all.Count, all.Select(t => t.SortOrder).Distinct().Count());
        }
    }

    [Fact]
    public async Task AProblemInTheMiddleOfASave_LeavesNothingHalfSaved()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            await repo.AddAsync(new TodoDraft("existing"), Now);
            await Raw.ExecAsync(db, "DROP TABLE todo_tags"); // the second half of every save will now fail

            var error = await Assert.ThrowsAsync<TodoStorageException>(() => repo.AddAsync(new TodoDraft("new", Tags: ["x"]), Now));

            Assert.Contains("save the new task", error.Message);
            Assert.Equal(1L, await Raw.CountAsync(db, "SELECT COUNT(*) FROM todos"));
        }
    }

    [Fact]
    public async Task ABrokenDatabase_ReportsAFriendlyError_InsteadOfCrashing()
    {
        var (temp, db, repo) = await CreateAsync();
        using (temp)
        {
            await Raw.ExecAsync(db, "DROP TABLE todo_tags; DROP TABLE todos;");

            var read = await Assert.ThrowsAsync<TodoStorageException>(() => repo.GetAllAsync());
            Assert.Contains("read your tasks", read.Message);
            Assert.NotNull(read.InnerException);
            await Assert.ThrowsAsync<TodoStorageException>(() => repo.DeleteAsync(1));
            await Assert.ThrowsAsync<TodoStorageException>(() => repo.SetCompletedAsync(1, true, Now));
            await Assert.ThrowsAsync<TodoStorageException>(() => repo.ReorderAsync([1]));
        }
    }

    [Fact]
    public async Task TheWholeStack_ServiceOverSqlite_BehavesAcrossARestart()
    {
        using var temp = new TempDatabase();
        var db = temp.Open();
        await db.InitializeAsync();
        var clock = new FixedClock(new DateTimeOffset(2026, 11, 10, 14, 0, 0, TimeSpan.Zero));
        var service = new TodoService(new SqliteTodoRepository(db), clock);

        var overdue = await service.CreateAsync(new TodoDraft("Overdue", DueDate: new DateOnly(2026, 11, 9), Tags: ["work"]));
        await service.CreateAsync(new TodoDraft("Today", DueDate: new DateOnly(2026, 11, 10), DueTime: new TimeOnly(18, 0), Priority: TodoPriority.High));
        var done = await service.CreateAsync(new TodoDraft("Done"));
        await service.SetCompletedAsync(done.Id, true);
        await service.DeleteAsync((await service.CreateAsync(new TodoDraft("Temporary"))).Id);

        var restarted = temp.Open();
        await restarted.InitializeAsync();
        var again = new TodoService(new SqliteTodoRepository(restarted), clock);

        Assert.Equal(new TodoSummary(Open: 2, Overdue: 1, DueToday: 1, Upcoming: 0, Completed: 1), await again.GetSummaryAsync());
        Assert.Equal(overdue.Id, (await again.QueryAsync(new TodoQuery(TodoView.Overdue))).Single().Id);
        Assert.Equal("Done", (await again.QueryAsync(new TodoQuery(TodoView.Completed))).Single().Title);
        Assert.True((await again.GetTagsAsync()).SequenceEqual(["work"]));
        Assert.Equal(3, (await again.GetAllAsync()).Count);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}

public class MigrationCompatibilityTests
{
    private static readonly Migration V1 = Migrations.All[0];

    private static SqliteDatabase OpenWithBackups(TempDatabase temp, IReadOnlyList<Migration>? migrations = null)
        => new(temp.FilePath, migrations, backupDirectory: Path.Combine(temp.Directory, "backups"));

    [Fact]
    public async Task UpgradingAMilestoneTwoDatabase_AddsTasks_KeepsSettings_AndBacksUpFirst()
    {
        using var temp = new TempDatabase();

        // 1) A database exactly as the previous release left it: version 1, with a saved setting.
        var old = temp.Open([V1]);
        await old.InitializeAsync();
        await new SqliteSettingsStore(old).SetAsync("mascot.settings", "precious");

        // 2) The new release opens it.
        var upgraded = OpenWithBackups(temp);
        await upgraded.InitializeAsync();

        Assert.Equal(2L, await TempDatabase.UserVersionAsync(upgraded));
        Assert.True(await TempDatabase.TableExistsAsync(upgraded, "todos"));
        Assert.True(await TempDatabase.TableExistsAsync(upgraded, "todo_tags"));
        Assert.Equal("precious", await new SqliteSettingsStore(upgraded).GetAsync<string>("mascot.settings"));

        // 3) Tasks work immediately on the upgraded database.
        var added = await new SqliteTodoRepository(upgraded).AddAsync(new TodoDraft("first task"), DateTime.UtcNow);
        Assert.Equal(1L, added.Id);

        // 4) A backup of the OLD state exists and is a valid database without the new tables.
        var backups = Directory.GetFiles(Path.Combine(temp.Directory, "backups"), "pre-migration-v1-to-v2-*.db");
        Assert.Equal(1, backups.Length);
        var backup = new SqliteDatabase(backups[0], [V1]);
        await backup.InitializeAsync();
        Assert.Equal("precious", await new SqliteSettingsStore(backup).GetAsync<string>("mascot.settings"));
        Assert.False(await TempDatabase.TableExistsAsync(backup, "todos"));
    }

    [Fact]
    public async Task AFreshDatabase_NeedsNoBackup()
    {
        using var temp = new TempDatabase();
        await OpenWithBackups(temp).InitializeAsync();
        Assert.False(Directory.Exists(Path.Combine(temp.Directory, "backups")) && Directory.GetFiles(Path.Combine(temp.Directory, "backups")).Length > 0);
    }

    [Fact]
    public async Task AnUpToDateDatabase_IsNotBackedUpOnEveryLaunch()
    {
        using var temp = new TempDatabase();
        await OpenWithBackups(temp).InitializeAsync();
        await OpenWithBackups(temp).InitializeAsync();
        await OpenWithBackups(temp).InitializeAsync();
        Assert.False(Directory.Exists(Path.Combine(temp.Directory, "backups")) && Directory.GetFiles(Path.Combine(temp.Directory, "backups")).Length > 0);
    }

    [Fact]
    public async Task OnlyTheNewestBackups_AreKept()
    {
        using var temp = new TempDatabase();
        var list = new List<Migration> { V1 };
        await OpenWithBackups(temp, list).InitializeAsync();

        for (var version = 2; version <= 9; version++)
        {
            list = [.. list, new Migration(version, $"extra {version}", $"CREATE TABLE extra{version} (id INTEGER);")];
            await OpenWithBackups(temp, list).InitializeAsync();
            await Task.Delay(5);
        }

        var backups = Directory.GetFiles(Path.Combine(temp.Directory, "backups"), "pre-migration-*.db");
        Assert.Equal(SqliteDatabase.BackupsToKeep, backups.Length);
        Assert.True(backups.Any(b => b.Contains("-to-v9-")), "the most recent backup is kept");
        Assert.False(backups.Any(b => b.Contains("v1-to-v2")), "the oldest are pruned");
    }

    [Fact]
    public async Task AFailedUpgrade_LeavesTheOldDatabaseIntactAndRestorable()
    {
        using var temp = new TempDatabase();
        var old = temp.Open([V1]);
        await old.InitializeAsync();
        await new SqliteSettingsStore(old).SetAsync("keep", "me");

        var broken = new Migration(2, "explodes", "CREATE TABLE half (id INTEGER); INSERT INTO nowhere VALUES (1);");
        var failing = OpenWithBackups(temp, [V1, broken]);
        await Assert.ThrowsAsync<DatabaseMigrationException>(() => failing.InitializeAsync());

        var check = temp.Open([V1]);
        await check.InitializeAsync();
        Assert.Equal(1L, await TempDatabase.UserVersionAsync(check));
        Assert.False(await TempDatabase.TableExistsAsync(check, "half"));
        Assert.Equal("me", await new SqliteSettingsStore(check).GetAsync<string>("keep"));
        Assert.Equal(1, Directory.GetFiles(Path.Combine(temp.Directory, "backups"), "pre-migration-*.db").Length);
    }
}

public class SqliteTodoRepositoryThreadingTests
{
    [Fact]
    public async Task ADatabaseCallThatHasToWait_DoesNotFreezeTheCallingUiThread()
    {
        // The provider's "async" methods are synchronous inside, so a call that waits for a lock would freeze a WPF UI thread
        // unless the repository moves the work off it. Hold the write lock from another connection and watch the UI thread.
        using var temp = new TempDatabase();
        var db = temp.Open();
        await db.InitializeAsync();
        var repo = new SqliteTodoRepository(db);
        using var ui = new UiThreadSimulator();

        await using var holder = await db.OpenConnectionAsync();
        var lockHeld = holder.BeginTransaction(deferred: false);

        var saved = new TaskCompletionSource<TodoItem>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(async () =>
        {
            // Starts on the "UI thread" and has to wait about 600 ms for the lock.
            try { saved.SetResult(await repo.AddAsync(new TodoDraft("waits for the lock"), DateTime.UtcNow)); }
            catch (Exception ex) { saved.SetException(ex); }
        });

        await Task.Delay(150); // let the save start waiting
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var uiAlive = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() => uiAlive.SetResult(stopwatch.Elapsed));

        var responseTime = await uiAlive.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(saved.Task.IsCompleted, "the save is still waiting for the lock");
        Assert.True(responseTime < TimeSpan.FromMilliseconds(250), $"the UI thread was stuck for {responseTime.TotalMilliseconds:0} ms while the database call waited");

        await Task.Delay(450);
        lockHeld.Rollback();                     // release the lock; the waiting save can now finish
        var item = await saved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(item.Id > 0);
    }
}
