using DanStore.Core;
using DanStore.Core.Downloads;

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
    [InlineData("Something went wrong. Try again.", "Something went wrong.", "Try again.")]
    [InlineData("Couldn't reach the download server. Check your internet.", "Couldn't reach the download server.", "Check your internet.")]
    [InlineData("Is this Wi-Fi asking you to sign in? Open your browser, then try again.", "Is this Wi-Fi asking you to sign in?", "Open your browser, then try again.")]
    [InlineData("Restart your PC! Then try again.", "Restart your PC!", "Then try again.")]
    [InlineData("  Something went wrong.   Try again.  ", "Something went wrong.", "Try again.")]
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
    [InlineData("Claude 19.9903.1.0 didn't install. Try again.", "Claude 19.9903.1.0 didn't install.", "Try again.")]
    [InlineData("Couldn't update to 19.9903.1.0. Try again.", "Couldn't update to 19.9903.1.0.", "Try again.")]
    [InlineData("Free up 1.2 GB on drive C:. Then try again.", "Free up 1.2 GB on drive C:.", "Then try again.")]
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
    [InlineData("Remove it in Windows Settings › Apps › Installed apps. Then try again.", "Remove it in Windows Settings › Apps › Installed apps.", "Then try again.")]
    [InlineData("Details are in the log (Settings › This PC › Open log).", "Details are in the log (Settings › This PC › Open log).", null)]
    [InlineData("Change it in Windows Settings > System > Storage. Then try again.", "Change it in Windows Settings > System > Storage.", "Then try again.")]
    [InlineData(@"DanStore can't save to D:\My.Apps\Down.loads. Choose another folder.", @"DanStore can't save to D:\My.Apps\Down.loads.", "Choose another folder.")]
    [InlineData("Windows wouldn't start setup.exe (error 193). Try again.", "Windows wouldn't start setup.exe (error 193).", "Try again.")]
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
    [InlineData("Turn on \"Set time automatically\". Then try again.", "Turn on \"Set time automatically\".", "Then try again.")]
    [InlineData("Windows said: \"The file is in use.\" Try again.", "Windows said: \"The file is in use.\"", "Try again.")]
    [InlineData("Windows said: “The file is in use.” Try again.", "Windows said: “The file is in use.”", "Try again.")]
    [InlineData("Choose \"Download the app's files…\" on its page. Then try again.", "Choose \"Download the app's files…\" on its page.", "Then try again.")]
    [InlineData("Select \"Try again.\" when it's back, then wait.", "Select \"Try again.\" when it's back, then wait.", null)]
    [InlineData("It's done (mostly.) Restart to finish.", "It's done (mostly.)", "Restart to finish.")]
    public void A_quote_or_a_bracket_closes_with_its_sentence(string text, string headline, string? details)
    {
        Assert.Equal((headline, details), ErrorText.Split(text));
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
        Assert.Equal("Something went wrong.", headline);
        Assert.Contains("Try again", details);
        Assert.Contains("Report this problem", details);
        Assert.DoesNotContain("log", LocalFileProblem.Unexpected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("kavangi", LocalFileProblem.Unexpected, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Retry", LocalFileProblem.Unexpected, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("The installer was cancelled.", "The installer was cancelled.")]
    [InlineData("Microsoft's servers took too long. Try again.", "Microsoft's servers took too long. Try again.")]
    [InlineData("Something went wrong. Try again. If it keeps happening, select Report this problem under Details.", "Something went wrong.")]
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
}
