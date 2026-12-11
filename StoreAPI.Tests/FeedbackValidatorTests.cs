using StoreAPI.Feedback;
using Xunit;

namespace StoreAPI.Tests;

public class FeedbackValidatorTests
{
    private static FeedbackRequest Good(string kind = "problem") => new()
    {
        ReportId = Guid.NewGuid().ToString(),
        Kind = kind,
        Reason = kind == "app-report" ? "wont-install" : null,
        AppName = kind == "app-suggestion" ? "Notion" : null,
        Message = "The page keeps going blank for me.",
        Source = "web",
    };

    [Fact]
    public void Message_under_10_characters_is_refused_with_plain_words()
    {
        var (value, error) = FeedbackValidator.Validate(Good() with { Message = "too short" });
        Assert.Null(value);
        Assert.Equal("Please write at least 10 characters.", error);
    }

    [Fact]
    public void App_report_without_reason_is_refused()
    {
        var (value, error) = FeedbackValidator.Validate(Good("app-report") with { Reason = null });
        Assert.Null(value);
        Assert.Equal("Please choose what's wrong with the app.", error);
    }

    [Fact]
    public void Suggestion_without_app_name_is_refused()
    {
        var (value, error) = FeedbackValidator.Validate(Good("app-suggestion") with { AppName = "  " });
        Assert.Null(value);
        Assert.Equal("Please tell us the name of the app.", error);
    }

    [Fact]
    public void Log_over_64KB_keeps_its_last_65536_characters()
    {
        var log = new string('a', 10000) + new string('b', 65536);
        var (value, error) = FeedbackValidator.Validate(Good() with { Log = log });
        Assert.Null(error);
        Assert.Equal(65536, value!.Log!.Length);
        Assert.All(value.Log, c => Assert.Equal('b', c));
    }

    [Fact]
    public void Message_over_4000_is_refused()
    {
        var (value, error) = FeedbackValidator.Validate(Good() with { Message = new string('x', 4001) });
        Assert.Null(value);
        Assert.Equal("Please keep your message under 4,000 characters.", error);
    }

    [Fact]
    public void A_contact_over_200_characters_is_refused_in_plain_words()
    {
        var (value, error) = FeedbackValidator.Validate(Good() with { Contact = new string('a', 190) + "@example.com" });
        Assert.Null(value);
        Assert.Equal("That email address is too long. Please use 200 characters or fewer.", error);
    }

    [Fact]
    public void A_contact_of_exactly_200_characters_is_accepted()
    {
        var contact = new string('a', 188) + "@example.com";
        Assert.Equal(200, contact.Length);
        var (value, error) = FeedbackValidator.Validate(Good() with { Contact = contact });
        Assert.Null(error);
        Assert.Equal(contact, value!.Contact);
    }

    // The person can't edit an error message, so a long one is cut, not refused.
    [Fact]
    public void Error_text_over_1000_characters_is_cut_to_1000_not_refused()
    {
        var text = new string('e', 1000) + new string('f', 500);
        var (value, error) = FeedbackValidator.Validate(Good() with { ErrorText = text });
        Assert.Null(error);
        Assert.Equal(new string('e', 1000), value!.ErrorText);
    }

    [Fact]
    public void A_cut_in_the_error_text_never_splits_a_character()
    {
        var text = new string('e', 999) + "\U0001F600" + "tail";
        var (value, error) = FeedbackValidator.Validate(Good() with { ErrorText = text });
        Assert.Null(error);
        Assert.Equal(new string('e', 999), value!.ErrorText);
    }

    [Fact]
    public void Unknown_kind_is_refused()
    {
        var (value, error) = FeedbackValidator.Validate(Good() with { Kind = "complaint" });
        Assert.Null(value);
        Assert.Equal("Please choose what you'd like to send.", error);
    }

    [Fact]
    public void Fields_are_trimmed_and_non_reports_drop_the_reason()
    {
        var (value, error) = FeedbackValidator.Validate(Good() with
        {
            Message = "  hello there, friend  ", Reason = "other", Contact = " me@x.test ",
        });
        Assert.Null(error);
        Assert.Equal("hello there, friend", value!.Message);
        Assert.Equal("me@x.test", value.Contact);
        Assert.Null(value.Reason);
    }
}
