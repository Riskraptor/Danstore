using System.Globalization;
using DanStore.Core.Jobs;

namespace DanStore.Tests;

/// <summary>What a screen reader says about a download or an install: whole words, no symbols.</summary>
public sealed class SpokenTextTests
{
    private const long MB = 1024 * 1024;

    private static T InUsEnglish<T>(Func<T> read)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            return read();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Percent_is_said_as_a_word_and_never_rounds_up_to_done()
    {
        Assert.Equal("48 percent", SpokenText.Percent(0.48));
        Assert.Equal("99 percent", SpokenText.Percent(0.999));
        Assert.Equal("100 percent", SpokenText.Percent(1));
        Assert.Equal("0 percent", SpokenText.Percent(double.NaN));
        Assert.Equal("0 percent", SpokenText.Percent(-3));
    }

    [Fact]
    public void Sentences_never_end_in_two_full_stops()
    {
        // Publishers such as "WhatsApp Inc." already end in a full stop.
        Assert.Equal("WhatsApp, WhatsApp Inc. 4.6 stars. Free", SpokenText.Sentences("WhatsApp, WhatsApp Inc.", "4.6 stars", "Free"));
        Assert.Equal("Notepad. Free", SpokenText.Sentences("Notepad", null, " ", "Free"));
        Assert.Equal("", SpokenText.Sentences());
    }

    [Fact]
    public void Each_step_of_a_job_reads_naturally()
    {
        Assert.Equal("Waiting to start", SpokenText.Progress(JobState.Queued, JobKind.Install, 0, false, 0, 0, null));
        Assert.Equal("Getting ready", SpokenText.Progress(JobState.Preparing, JobKind.Install, 0, false, 0, 0, null));
        Assert.Equal("Downloading, 48 percent, 12.0 MB of 25.0 MB",
            InUsEnglish(() => SpokenText.Progress(JobState.Downloading, JobKind.Install, 0.48, true, 12 * MB, 25 * MB, null)));
        Assert.Equal("Downloading, 48 percent, 12.0 MB of 25.0 MB, 6 seconds left",
            InUsEnglish(() => SpokenText.Progress(JobState.Downloading, JobKind.Install, 0.48, true, 12 * MB, 25 * MB, TimeSpan.FromSeconds(6))));
        Assert.Equal("Downloading", SpokenText.Progress(JobState.Downloading, JobKind.Install, 0, false, 0, 0, null));
        Assert.Equal("Checking the download", SpokenText.Progress(JobState.Verifying, JobKind.Install, 1, true, 0, 0, null));
        Assert.Equal("Installing, 63 percent", SpokenText.Progress(JobState.Installing, JobKind.Install, 0.63, true, 0, 0, null));
        Assert.Equal("Updating, 63 percent", SpokenText.Progress(JobState.Installing, JobKind.Update, 0.63, true, 0, 0, null));
        Assert.Equal("Installing", SpokenText.Progress(JobState.Installing, JobKind.Install, 0, false, 0, 0, null));
        Assert.Equal("Paused at 50 percent, 10.0 MB of 20.0 MB",
            InUsEnglish(() => SpokenText.Progress(JobState.Paused, JobKind.Install, 0.5, true, 10 * MB, 20 * MB, null)));
        Assert.Equal("Installed", SpokenText.Progress(JobState.Completed, JobKind.Install, 1, true, 0, 0, null));
        Assert.Equal("Updated", SpokenText.Progress(JobState.Completed, JobKind.Update, 1, true, 0, 0, null));
        Assert.Equal("Saved", SpokenText.Progress(JobState.Completed, JobKind.Download, 1, true, 0, 0, null));
        Assert.Equal("Couldn't finish", SpokenText.Progress(JobState.Failed, JobKind.Install, 0, false, 0, 0, null));
        Assert.Equal("Cancelled", SpokenText.Progress(JobState.Cancelled, JobKind.Install, 0, false, 0, 0, null));
    }

    [Fact]
    public void Nothing_is_said_with_symbols_or_raw_fractions()
    {
        foreach (var state in Enum.GetValues<JobState>())
        {
            foreach (var kind in Enum.GetValues<JobKind>())
            {
                var text = SpokenText.Progress(state, kind, 0.48, true, 12 * MB, 25 * MB, TimeSpan.FromMinutes(3));
                Assert.False(string.IsNullOrWhiteSpace(text), $"{state} {kind}");
                Assert.DoesNotContain("0.48", text);
                Assert.DoesNotContain("%", text);
                Assert.DoesNotContain("·", text);
                Assert.DoesNotContain("…", text);
            }
        }
    }

    [Fact]
    public void Time_left_is_said_in_full_words()
    {
        Assert.Equal("1 second left", SpokenText.TimeLeft(TimeSpan.FromMilliseconds(200)));
        Assert.Equal("6 seconds left", SpokenText.TimeLeft(TimeSpan.FromSeconds(6)));
        Assert.Equal("1 minute left", SpokenText.TimeLeft(TimeSpan.FromSeconds(60)));
        Assert.Equal("3 minutes left", SpokenText.TimeLeft(TimeSpan.FromSeconds(150)));
        Assert.Equal("1 hour left", SpokenText.TimeLeft(TimeSpan.FromHours(1)));
        Assert.Equal("1 hour 5 minutes left", SpokenText.TimeLeft(TimeSpan.FromMinutes(65)));
        Assert.Equal("2 hours 1 minute left", SpokenText.TimeLeft(TimeSpan.FromMinutes(121)));
    }

    [Fact]
    public void A_card_names_the_step_but_not_each_bit_of_progress()
    {
        Assert.Equal("Waiting to install", SpokenText.Brief(JobState.Queued, JobKind.Install));
        Assert.Equal("Installing", SpokenText.Brief(JobState.Downloading, JobKind.Install));
        Assert.Equal("Installing", SpokenText.Brief(JobState.Installing, JobKind.LocalPackage));
        Assert.Equal("Updating", SpokenText.Brief(JobState.Verifying, JobKind.Update));
        Assert.Equal("Downloading", SpokenText.Brief(JobState.Downloading, JobKind.Download));
        Assert.Equal("Paused", SpokenText.Brief(JobState.Paused, JobKind.Install));
        Assert.Null(SpokenText.Brief(JobState.Completed, JobKind.Install));
        Assert.Null(SpokenText.Brief(JobState.Failed, JobKind.Install));
    }

    [Fact]
    public void All_the_updates_together_read_as_one_sentence()
    {
        Assert.Equal("Updating 5 apps, 43 percent, 180 MB of 420 MB, 3 minutes left",
            InUsEnglish(() => SpokenText.Overall("Updating", 5, 0.43, 180 * MB, 420 * MB, TimeSpan.FromMinutes(3))));
        Assert.Equal("Updating 1 app", SpokenText.Overall("Updating", 1, null, 0, 0, null));
    }

    [Fact]
    public void Each_new_step_is_announced_once_in_plain_words()
    {
        Assert.Equal("Downloading Spotify", SpokenText.Step(JobState.Downloading, JobKind.Install, "Spotify"));
        Assert.Equal("Installing Spotify", SpokenText.Step(JobState.Installing, JobKind.Install, "Spotify"));
        Assert.Equal("Updating Spotify", SpokenText.Step(JobState.Installing, JobKind.Update, "Spotify"));
        Assert.Equal("Spotify is paused", SpokenText.Step(JobState.Paused, JobKind.Install, "Spotify"));
        Assert.Equal("Spotify was cancelled", SpokenText.Step(JobState.Cancelled, JobKind.Install, "Spotify"));
        // The quick steps in between, and the end (a note says that), are not announced.
        Assert.Null(SpokenText.Step(JobState.Preparing, JobKind.Install, "Spotify"));
        Assert.Null(SpokenText.Step(JobState.Verifying, JobKind.Install, "Spotify"));
        Assert.Null(SpokenText.Step(JobState.Completed, JobKind.Install, "Spotify"));
        Assert.Null(SpokenText.Step(JobState.Failed, JobKind.Install, "Spotify"));
    }

    [Fact]
    public void A_job_tells_listeners_when_its_spoken_progress_changes()
    {
        var job = new InstallJob(new JobRequest { Title = "Spotify" });
        var changes = new List<string?>();
        job.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        job.State = JobState.Downloading;
        job.Total = 25 * MB;
        job.Received = 12 * MB;

        Assert.Equal(3, changes.Count(c => c == nameof(InstallJob.SpokenProgress)));
        Assert.StartsWith("Downloading, 48 percent", InUsEnglish(() => job.SpokenProgress));
    }

    [Fact]
    public void The_button_that_starts_a_job_again_says_what_it_will_do()
    {
        var job = new InstallJob(new JobRequest { Title = "Spotify" });
        var changes = new List<string?>();
        job.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        job.State = JobState.Paused;
        Assert.Equal("Resume Spotify", job.ResumeName);
        Assert.Contains(nameof(InstallJob.ResumeName), changes);
        job.State = JobState.Failed;
        Assert.Equal("Try Spotify again", job.ResumeName);
    }
}
