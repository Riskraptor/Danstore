using DanStore.Core;
using DanStore.Core.Downloads;
using DanStore.Core.Jobs;

namespace DanStore.Tests;

/// <summary>
/// A failure shows one short line, its headline, with the rest a click away.
/// The headline is the first sentence of the message, so the split has to
/// find where that sentence really ends: not inside a version number, an
/// "e.g.", a path or a quote.
/// </summary>
public sealed class ErrorTextTests
{
    [Theory]
    [InlineData("Something went wrong. Check your connection.", "Something went wrong.", "Check your connection.")]
    [InlineData("Couldn't reach the download server. Check your internet.", "Couldn't reach the download server.", "Check your internet.")]
    [InlineData("Is this Wi-Fi asking you to sign in? Open your browser, then try again.", "Is this Wi-Fi asking you to sign in?", "Open your browser, then try again.")]
    [InlineData("  Something went wrong.   Check your connection.  ", "Something went wrong.", "Check your connection.")]
    public void The_headline_is_the_first_sentence_and_the_details_the_rest(string text, string headline, string details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Didn't finish")]
    [InlineData("Windows couldn't install the app.")]
    [InlineData("The installer was cancelled.")]
    [InlineData("Is this Wi-Fi asking you to sign in?")]
    public void One_sentence_is_all_headline(string text)
    {
        Assert.Equal((text, null), ErrorText.Split(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_text_is_an_empty_headline(string? text)
    {
        Assert.Equal(("", null), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Claude 19.9903.1.0 didn't install. Restart your PC.", "Claude 19.9903.1.0 didn't install.", "Restart your PC.")]
    [InlineData("Couldn't update to 19.9903.1.0. Restart your PC.", "Couldn't update to 19.9903.1.0.", "Restart your PC.")]
    [InlineData("Free up 1.2 GB on drive C:. Then choose Install.", "Free up 1.2 GB on drive C:.", "Then choose Install.")]
    public void A_version_number_or_a_size_is_not_a_sentence_end(string text, string headline, string details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Another program, e.g. antivirus, is using it. Wait a moment.", "Another program, e.g. antivirus, is using it.", "Wait a moment.")]
    [InlineData("Another program (e.g. Windows Defender) is using it. Wait a moment.", "Another program (e.g. Windows Defender) is using it.", "Wait a moment.")]
    [InlineData("Its drive, i.e. Windows' apps drive, is full. Free up some space.", "Its drive, i.e. Windows' apps drive, is full.", "Free up some space.")]
    [InlineData("Close it. then try again. Or not.", "Close it. then try again.", "Or not.")]
    public void An_abbreviation_or_a_word_in_lower_case_after_a_full_stop_carries_on_the_sentence(string text, string headline, string details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Remove it in Windows Settings › Apps › Installed apps. Then reinstall it.", "Remove it in Windows Settings › Apps › Installed apps.", "Then reinstall it.")]
    [InlineData("Details are in the log (Settings › This PC › Open log).", "Details are in the log (Settings › This PC › Open log).", null)]
    [InlineData("Change it in Windows Settings > System > Storage. Then reinstall it.", "Change it in Windows Settings > System > Storage.", "Then reinstall it.")]
    [InlineData(@"DanStore can't save to D:\My.Apps\Down.loads. Choose another folder.", @"DanStore can't save to D:\My.Apps\Down.loads.", "Choose another folder.")]
    [InlineData("Windows wouldn't start setup.exe (error 193). Restart your PC.", "Windows wouldn't start setup.exe (error 193).", "Restart your PC.")]
    public void Paths_and_file_names_stay_whole(string text, string headline, string? details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("DanStore had to close.\n\nYour downloads are kept.", "DanStore had to close.", "Your downloads are kept.")]
    [InlineData("DanStore had to close.\r\nYour downloads are kept.\r\nThey carry on next time.", "DanStore had to close.", "Your downloads are kept. They carry on next time.")]
    [InlineData("A heading without a full stop\nThe rest of it.", "A heading without a full stop", "The rest of it.")]
    [InlineData("\nSomething went wrong.\nTry again.", "Something went wrong.", "Try again.")]
    public void A_new_line_ends_the_headline(string text, string headline, string details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Turn on \"Set time automatically\". Then check again.", "Turn on \"Set time automatically\".", "Then check again.")]
    [InlineData("Windows said: \"The file is in use.\" Close it first.", "Windows said: \"The file is in use.\"", "Close it first.")]
    [InlineData("Windows said: “The file is in use.” Close it first.", "Windows said: “The file is in use.”", "Close it first.")]
    [InlineData("Choose \"Download the app's files…\" on its page. Then install them.", "Choose \"Download the app's files…\" on its page.", "Then install them.")]
    [InlineData("Select \"Try again.\" when it's back, then wait.", "Select \"Try again.\" when it's back, then wait.", null)]
    [InlineData("It's done (mostly.) Restart to finish.", "It's done (mostly.)", "Restart to finish.")]
    public void A_quote_or_a_bracket_closes_with_its_sentence(string text, string headline, string? details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Something went wrong. Try again.", "Something went wrong. Try again.", null)]
    [InlineData("Something went wrong. Try again. If it keeps happening, select Report this problem.",
        "Something went wrong. Try again.", "If it keeps happening, select Report this problem.")]
    [InlineData("Microsoft's servers took too long. Try again later. They may be busy.", "Microsoft's servers took too long. Try again later.", "They may be busy.")]
    [InlineData("The download stopped halfway. Then try again.", "The download stopped halfway. Then try again.", null)]
    // Longer, or not "try again": details, as before.
    [InlineData("The Store's servers are busy. Try again in a few minutes.", "The Store's servers are busy.", "Try again in a few minutes.")]
    [InlineData("The download stopped halfway. Try opening DanStore again.", "The download stopped halfway.", "Try opening DanStore again.")]
    [InlineData("Something went wrong.\nTry again.", "Something went wrong.", "Try again.")]
    public void A_short_try_again_after_the_headline_stays_on_its_line(string text, string headline, string? details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Mr. Bean's installer couldn't start. Get it from the publisher.", "Mr. Bean's installer couldn't start.", "Get it from the publisher.")]
    [InlineData("Dr. Mario World needs Windows 11. Update Windows first.", "Dr. Mario World needs Windows 11.", "Update Windows first.")]
    [InlineData("Mrs. and Ms. Pac-Man are open. Close them first.", "Mrs. and Ms. Pac-Man are open.", "Close them first.")]
    [InlineData("The St. Louis Post app didn't install. Restart your PC.", "The St. Louis Post app didn't install.", "Restart your PC.")]
    [InlineData("Contoso Inc. and Fabrikam Ltd. sign it. Windows doesn't trust them.", "Contoso Inc. and Fabrikam Ltd. sign it.", "Windows doesn't trust them.")]
    [InlineData("Ford Motor Co. Owner didn't install. Restart your PC.", "Ford Motor Co. Owner didn't install.", "Restart your PC.")]
    [InlineData("Radio No. 1 couldn't update. Restart your PC.", "Radio No. 1 couldn't update.", "Restart your PC.")]
    [InlineData("Windows couldn't install Kahoot! Play & create quizzes. Restart your PC.", "Windows couldn't install Kahoot! Play & create quizzes.", "Restart your PC.")]
    [InlineData("Yahoo! Mail couldn't start. Restart your PC.", "Yahoo! Mail couldn't start.", "Restart your PC.")]
    public void A_name_with_a_full_stop_or_an_exclamation_mark_stays_whole(string text, string headline, string details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Theory]
    [InlineData("Fixed. Restart your PC to finish.", "Fixed. Restart your PC to finish.", null)]
    [InlineData("Done. Windows needs a restart. Restart your PC.", "Done. Windows needs a restart.", "Restart your PC.")]
    [InlineData("It failed. Windows didn't say why. Restart your PC.", "It failed. Windows didn't say why.", "Restart your PC.")]
    public void A_first_sentence_too_short_to_be_a_headline_runs_on(string text, string headline, string? details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
    }

    [Fact]
    public void The_apps_own_name_never_ends_the_headline()
    {
        const string text = "Windows couldn't install J. River Media Center. Restart your PC.";
        Assert.Equal(("Windows couldn't install J. River Media Center.", "Restart your PC."), ErrorText.Split(text, "J. River Media Center"));
        Assert.Equal("Windows couldn't install J. River Media Center.", ErrorText.HeadlineOf(text, "j. river media center"));
        Assert.Equal("Windows couldn't install J. River Media Center.", ErrorText.Brief(
            "Windows couldn't install J. River Media Center. Restart your PC, then try again, and if it fails again, get it from the publisher.", "J. River Media Center"));
        // A job knows its name.
        var job = new InstallJob(new JobRequest { Title = "J. River Media Center" }) { Error = text, State = JobState.Failed };
        Assert.Equal("Windows couldn't install J. River Media Center.", job.ErrorHeadline);
        Assert.Equal("Restart your PC.", job.ErrorMore);
    }

    [Fact]
    public void A_message_saved_by_1_2_0_still_splits_sensibly()
    {
        const string saved = "Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact.";
        var (headline, details) = ErrorText.Split(saved);
        Assert.Equal("Something unexpected stopped this.", headline);
        Assert.StartsWith("Select Retry.", details);
        Assert.EndsWith("danstore.kavangi.co.ke/contact.", details);
    }

    [Fact]
    public void The_1_2_0_unexpected_failure_is_brought_up_to_date_and_nothing_else_changes()
    {
        Assert.Equal(LocalFileProblem.Unexpected, ErrorText.FromOlderVersion(
            "Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact."));
        Assert.Equal("The installer was cancelled.", ErrorText.FromOlderVersion("The installer was cancelled."));
        Assert.Null(ErrorText.FromOlderVersion(null));
    }

    [Fact]
    public void The_unexpected_failure_has_a_short_headline_and_never_asks_for_the_log()
    {
        var (headline, details) = ErrorText.Split(LocalFileProblem.Unexpected);
        Assert.Equal("Something went wrong. Try again.", headline);
        Assert.Equal("If it keeps happening, select Report this problem.", details);
        // The details sit under Details, so they don't send people there.
        Assert.DoesNotContain("Details", LocalFileProblem.Unexpected, StringComparison.Ordinal);
        Assert.DoesNotContain("log", LocalFileProblem.Unexpected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("kavangi", LocalFileProblem.Unexpected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Retry", LocalFileProblem.Unexpected, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("The installer was cancelled.", "The installer was cancelled.")]
    [InlineData("Microsoft's servers took too long. Try again.", "Microsoft's servers took too long. Try again.")]
    [InlineData("Something went wrong. Try again. If it keeps happening, select Report this problem under Details.", "Something went wrong. Try again.")]
    // The button it names is only on the Downloads line: a note in the corner leaves it out.
    [InlineData("Something went wrong. Try again. If it keeps happening, select Report this problem.", "Something went wrong. Try again.")]
    [InlineData("Couldn't reach the download server. Check your internet connection.", "Couldn't reach the download server. Check your internet connection.")]
    [InlineData("This app needs a newer device driver. Update your graphics, audio or other drivers, then try again.", "This app needs a newer device driver.")]
    public void A_note_in_the_corner_says_the_headline_and_the_details_only_when_they_are_short(string text, string brief)
    {
        Assert.Equal(brief, ErrorText.Brief(text));
    }

    [Fact]
    public void A_brief_of_nothing_is_nothing()
    {
        Assert.Null(ErrorText.Brief(null));
        Assert.Equal("", ErrorText.Brief(""));
    }

    // ---- The failed line ----

    [Fact]
    public void A_failed_job_gives_its_headline_the_rest_and_everything_for_screen_readers()
    {
        var job = new InstallJob(new JobRequest { Title = "Claude", ProductId = "9NT1R1C2HH7J" })
        {
            Error = LocalFileProblem.Unexpected,
            ErrorDetails = "Error code 0x80004005",
            State = JobState.Failed,
        };

        Assert.Equal("Something went wrong. Try again.", job.ErrorHeadline);
        Assert.Equal("If it keeps happening, select Report this problem.", job.ErrorMore);
        Assert.True(job.HasErrorMore);
        Assert.Equal($"{LocalFileProblem.Unexpected} Error code 0x80004005", job.ErrorSpoken);
        // Saved whole, and the status the other pages fall back on is the whole message too.
        Assert.Equal(LocalFileProblem.Unexpected, job.Error);
        Assert.Equal(LocalFileProblem.Unexpected, job.StatusText);
    }

    [Fact]
    public void A_one_sentence_failure_has_nothing_more_and_no_code_to_say()
    {
        var job = new InstallJob(new JobRequest { Title = "Sample" }) { Error = "The installer was cancelled.", State = JobState.Failed };

        Assert.Equal("The installer was cancelled.", job.ErrorHeadline);
        Assert.Null(job.ErrorMore);
        Assert.False(job.HasErrorMore);
        Assert.Equal("The installer was cancelled.", job.ErrorSpoken);
    }

    [Fact]
    public void The_headline_follows_the_error_as_it_changes()
    {
        var job = new InstallJob(new JobRequest { Title = "Sample" }) { State = JobState.Failed };
        var changed = new List<string?>();
        job.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        job.Error = "Microsoft's servers are busy. Try again in a few minutes.";
        job.ErrorDetails = "HTTP 503";

        Assert.Equal("Microsoft's servers are busy.", job.ErrorHeadline);
        Assert.Contains(nameof(InstallJob.ErrorHeadline), changed);
        Assert.Contains(nameof(InstallJob.ErrorMore), changed);
        Assert.Contains(nameof(InstallJob.HasErrorMore), changed);
        Assert.Contains(nameof(InstallJob.ErrorSpoken), changed);
        Assert.Equal("Microsoft's servers are busy. Try again in a few minutes. HTTP 503", job.ErrorSpoken);
    }

    [Fact]
    public void Details_left_open_close_when_the_job_tries_again()
    {
        var job = new InstallJob(new JobRequest { Title = "Sample" }) { Error = LocalFileProblem.Unexpected, State = JobState.Failed };
        job.ShowErrorMore = true;

        job.State = JobState.Queued;

        Assert.False(job.ShowErrorMore);
    }
}
