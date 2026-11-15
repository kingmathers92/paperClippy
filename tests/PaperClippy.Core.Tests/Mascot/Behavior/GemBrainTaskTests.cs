using PaperClippy.Core.Mascot;
using PaperClippy.Core.Mascot.Animation;
using PaperClippy.Core.Mascot.Behavior;
using PaperClippy.Core.Personality;
using PaperClippy.Core.Speech;
using PaperClippy.Core.Tests.Support;
using PaperClippy.Core.Todos;
using Xunit;

namespace PaperClippy.Core.Tests.Mascot.Behavior;

public class GemTaskMenuTests
{
    private static BrainRig Rig() => new(MascotSettings.Default with { FirstRunDone = true, Chatter = ChatterFrequency.Never });

    private static string[] Labels(BrainRig rig) => rig.Stage.Bubble!.Choices!.Select(c => c.Label).ToArray();

    [Fact]
    public void TheMenu_OffersTheFourTaskActions_FirstWithoutLosingAnythingElse()
    {
        var rig = Rig();
        rig.Click(0.5);

        var choices = rig.Stage.Bubble!.Choices!;
        Assert.True(choices.Take(4).Select(c => c.Id).SequenceEqual(["task:new", "task:open", "task:today", "task:overdue"]));
        Assert.True(choices.Skip(4).Select(c => c.Id).SequenceEqual(["chat", "tour", "page:look", "settings", "quiet", "nap", "hide", "exit"]));
        Assert.Equal("New task…", choices[0].Label);
        Assert.Equal("My tasks", choices[1].Label);
    }

    [Fact]
    public void TheMenu_ShowsCounts_OnlyWhenThereIsSomethingToCount()
    {
        var rig = Rig();
        rig.Click(3);   // spaced out: three quick clicks would count as a poke
        Assert.Contains("Today's tasks", Labels(rig));
        Assert.Contains("Overdue tasks", Labels(rig));

        rig.Click(3);   // spaced out: three quick clicks would count as a poke // close
        rig.Brain.SetTaskSummary(new TodoSummary(Open: 7, Overdue: 2, DueToday: 3, Upcoming: 2, Completed: 4));
        rig.Click(3);   // spaced out: three quick clicks would count as a poke
        Assert.Contains("Today's tasks (3)", Labels(rig));
        Assert.Contains("Overdue tasks (2)", Labels(rig));

        rig.Click(3);   // spaced out: three quick clicks would count as a poke
        rig.Brain.SetTaskSummary(TodoSummary.Empty);
        rig.Click(3);   // spaced out: three quick clicks would count as a poke
        Assert.Contains("Today's tasks", Labels(rig));
        Assert.Contains("Overdue tasks", Labels(rig));
    }

    [Fact]
    public void EachTaskAction_AsksTheShellForTheRightThing_AndClosesTheMenu()
    {
        var expected = new Dictionary<string, HostCommand>
        {
            ["task:new"] = HostCommand.NewTask,
            ["task:open"] = HostCommand.OpenTasks,
            ["task:today"] = HostCommand.OpenTodayTasks,
            ["task:overdue"] = HostCommand.OpenOverdueTasks,
        };

        foreach (var (id, command) in expected)
        {
            var rig = Rig();
            rig.Click(0.5);
            rig.Brain.OnBubbleChoice(id);

            Assert.True(rig.Stage.Commands.SequenceEqual([command]), id);
            Assert.Null(rig.Stage.Bubble);
        }
    }

    [Fact]
    public void AnUnknownTaskAction_IsHarmless()
    {
        var rig = Rig();
        rig.Click(0.5);
        rig.Brain.OnBubbleChoice("task:explode");
        Assert.Empty(rig.Stage.Commands);
    }
}

public class GemTaskReactionTests
{
    private static BrainRig Rig(MascotSettings? settings = null)
    {
        var rig = new BrainRig(settings ?? MascotSettings.Default with { FirstRunDone = true });
        rig.Advance(40); // let the startup greeting come and go
        rig.Stage.Bubble = null;
        return rig;
    }

    [Fact]
    public void CreatingATask_GetsAnEncouragingWord()
    {
        var rig = Rig();
        rig.Brain.OnTaskCreated();

        Assert.True(BrainRig.Texts(MessageCategory.TaskCreated).Contains(rig.Stage.Bubble!.Text), rig.Stage.Bubble.Text);
        Assert.Equal(SpeechPriority.Normal, rig.Stage.Bubble.Priority);
    }

    [Fact]
    public void Gem_DoesNotCommentOnEveryTask_WhenSeveralAreAddedQuickly()
    {
        var rig = Rig();
        rig.Brain.OnTaskCreated();
        var first = rig.Stage.Shown.Count;
        rig.Advance(2);
        rig.Brain.OnTaskCreated();
        rig.Advance(2);
        rig.Brain.OnTaskCreated();
        Assert.Equal(first, rig.Stage.Shown.Count);

        rig.Advance(30);
        rig.Brain.OnTaskCreated();
        Assert.Equal(first + 1, rig.Stage.Shown.Count);
    }

    [Fact]
    public void CompletingATask_GetsACongratulation()
    {
        var rig = Rig();
        rig.Brain.OnTaskCompleted(openRemaining: 4);

        Assert.True(BrainRig.Texts(MessageCategory.TaskCompleted).Contains(rig.Stage.Bubble!.Text), rig.Stage.Bubble.Text);
    }

    [Fact]
    public void ClearingTheLastTask_EarnsConfettiFirst_ThenAWordAboutTheEmptyList()
    {
        var rig = Rig();
        rig.Brain.OnTaskCompleted(openRemaining: 0);

        Assert.Equal(MascotState.Celebrating, rig.Brain.State);
        Assert.Null(rig.Stage.Bubble);

        rig.Advance(3.0);
        Assert.True(BrainRig.Texts(MessageCategory.NoTasks).Contains(rig.Stage.Bubble!.Text), rig.Stage.Bubble.Text);
    }

    [Fact]
    public void InQuietMode_Gem_StillCelebratesSilently()
    {
        var rig = Rig(MascotSettings.Default with { FirstRunDone = true, QuietMode = true });
        var shown = rig.Stage.Shown.Count;

        rig.Brain.OnTaskCompleted(openRemaining: 3);
        Assert.Equal(MascotState.Celebrating, rig.Brain.State);
        Assert.Equal(shown, rig.Stage.Shown.Count);

        rig.Advance(4);
        rig.Brain.OnTaskCompleted(openRemaining: 2);
        Assert.Equal(MascotState.Happy, rig.Brain.State); // confetti at most every 20 seconds

        rig.Advance(25);
        rig.Brain.OnTaskCompleted(openRemaining: 1);
        Assert.Equal(MascotState.Celebrating, rig.Brain.State);
        Assert.Equal(shown, rig.Stage.Shown.Count);
    }

    [Fact]
    public void InQuietMode_CreatingATask_StillBouncesButSaysNothing()
    {
        var rig = Rig(MascotSettings.Default with { FirstRunDone = true, QuietMode = true });
        rig.Stage.Recorded = [];
        var shown = rig.Stage.Shown.Count;

        rig.Brain.OnTaskCreated();
        rig.Advance(0.5);

        Assert.Equal(shown, rig.Stage.Shown.Count);
        Assert.True(rig.Stage.Recorded.Min(p => p.OffsetY) < -5, "Gem hops");
    }

    [Fact]
    public void WhenGemIsToldNeverToChatter_ItAlsoStaysQuietAboutTasks()
    {
        var rig = Rig(MascotSettings.Default with { FirstRunDone = true, Chatter = ChatterFrequency.Never });
        var shown = rig.Stage.Shown.Count;
        rig.Brain.OnTaskCreated();
        rig.Brain.OnTaskCompleted(2);
        Assert.Equal(shown, rig.Stage.Shown.Count);
    }

    [Fact]
    public void AHiddenOrSleepingGem_DoesNotReact()
    {
        var hidden = Rig();
        hidden.Brain.OnHidden();
        var poses = hidden.Stage.PoseCount;
        hidden.Brain.OnTaskCreated();
        hidden.Brain.OnTaskCompleted(0);
        Assert.Equal(poses, hidden.Stage.PoseCount);
        Assert.Equal(0, hidden.Time.Pending);

        var asleep = Rig();
        asleep.Brain.OnBubbleChoice("nap");
        asleep.Brain.OnClicked(); // wake... then put to sleep again
        asleep.Click(0.5);
        asleep.Brain.OnBubbleChoice("nap");
        Assert.True(asleep.Brain.IsAsleep);
        var shown = asleep.Stage.Shown.Count;
        asleep.Brain.OnTaskCreated();
        Assert.Equal(shown, asleep.Stage.Shown.Count);
        Assert.True(asleep.Brain.IsAsleep);
    }
}

public class GemOverdueReminderTests
{
    private static MascotSettings Settings(Action<MascotSettings>? _ = null) => MascotSettings.Default with { FirstRunDone = true };

    private static HashSet<string> Overdue => BrainRig.Texts(MessageCategory.TasksOverdue);

    [Fact]
    public void WithOverdueTasks_GemMentionsThemOnce_ShortlyAfterTheGreeting()
    {
        var rig = new BrainRig(Settings());
        rig.Brain.SetTaskSummary(new TodoSummary(Open: 3, Overdue: 2, DueToday: 0, Upcoming: 1, Completed: 0));
        var texts = new List<(double At, string Text)>();
        rig.Stage.BubbleShown += c => texts.Add((rig.Time.Now.TotalSeconds, c.Text));

        rig.Advance(120);

        var reminders = texts.Where(t => Overdue.Contains(t.Text)).ToList();
        Assert.Equal(1, reminders.Count);
        Assert.True(reminders[0].At is > 20 and < 40, $"a gentle word a little after the greeting, at {reminders[0].At:0}s");
        Assert.True(texts.Any(t => BrainRig.Texts(MessageCategory.Startup).Contains(t.Text)), "the normal greeting still comes first");
    }

    [Fact]
    public void WithNothingOverdue_OrInQuietMode_GemSaysNothingAboutTasks()
    {
        var clear = new BrainRig(Settings());
        clear.Brain.SetTaskSummary(new TodoSummary(Open: 5, Overdue: 0, DueToday: 2, Upcoming: 3, Completed: 1));
        clear.Advance(120);
        Assert.False(clear.Stage.Shown.Any(b => Overdue.Contains(b.Text)));

        var quiet = new BrainRig(Settings() with { QuietMode = true });
        quiet.Brain.SetTaskSummary(new TodoSummary(2, 2, 0, 0, 0));
        quiet.Advance(120);
        Assert.Empty(quiet.Stage.Shown);
    }

    [Fact]
    public void DuringTheDay_AnOccasionalReminder_IsMixedIntoNormalChatter()
    {
        var rig = new BrainRig(Settings() with { Chatter = ChatterFrequency.Often });
        rig.Brain.SetTaskSummary(new TodoSummary(4, 3, 1, 0, 0));
        var all = new List<string>();
        rig.Stage.BubbleShown += c => all.Add(c.Text);
        rig.Advance(8 * 3600);

        var reminders = all.Count(Overdue.Contains);
        var other = all.Count(t => !Overdue.Contains(t));
        Assert.True(reminders >= 3, $"reminders: {reminders}");
        Assert.True(other >= 8, $"ordinary chatter still dominates: {other}");
        Assert.True(reminders < other, "reminders are the minority");
    }

    [Fact]
    public void OnceTasksAreCaughtUp_TheRemindersStop()
    {
        var rig = new BrainRig(Settings() with { Chatter = ChatterFrequency.Often });
        rig.Brain.SetTaskSummary(new TodoSummary(4, 3, 1, 0, 0));
        rig.Advance(2 * 3600);

        rig.Brain.SetTaskSummary(new TodoSummary(1, 0, 1, 0, 3));
        var later = new List<string>();
        rig.Stage.BubbleShown += c => later.Add(c.Text);
        rig.Advance(8 * 3600);

        Assert.True(later.Count > 5);
        Assert.False(later.Any(Overdue.Contains));
    }
}
