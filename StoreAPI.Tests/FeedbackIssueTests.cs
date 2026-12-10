using StoreAPI.Feedback;
using Xunit;

namespace StoreAPI.Tests;

public class FeedbackIssueTests
{
    private static FeedbackRequest Base(string kind) => new()
    {
        ReportId = "3f2b8c1e-0000-4000-8000-000000000001",
        Kind = kind,
        Message = "Something to say about it.",
        Source = "app",
    };

    [Fact]
    public void App_report_title_reads_Report_name_id_reason_code()
    {
        var issue = FeedbackIssue.Compose(Base("app-report") with
        {
            AppName = "WhatsApp", ProductId = "9NKSQGP7F2NH", Reason = "wont-install", ErrorCode = "0x80073CFD",
        });
        Assert.Equal("Report: WhatsApp (9NKSQGP7F2NH) won't install, 0x80073CFD", issue.Title);
        Assert.Equal(["app-report", "wont-install", "from-app"], issue.Labels);
    }

    [Fact]
    public void Suggestion_title()
    {
        var issue = FeedbackIssue.Compose(Base("app-suggestion") with { AppName = "Notion", Source = "web" });
        Assert.Equal("Suggest an app: Notion", issue.Title);
        Assert.Equal(["app-suggestion", "from-web"], issue.Labels);
    }

    [Fact]
    public void Idea_title_is_first_line_of_message_cut_to_80()
    {
        var issue = FeedbackIssue.Compose(Base("idea") with { Message = new string('x', 200) + "\nsecond line" });
        Assert.Equal("Idea: " + new string('x', 79) + "…", issue.Title);
        Assert.DoesNotContain('\n', issue.Title);
        Assert.True(issue.Title.Length <= 120);

        var short1 = FeedbackIssue.Compose(Base("idea") with { Message = "dark mode schedule\nplease" });
        Assert.Equal("Idea: dark mode schedule", short1.Title);
    }

    [Fact]
    public void Log_goes_in_a_tilde_fence_and_mentions_are_defused()
    {
        var issue = FeedbackIssue.Compose(Base("problem") with
        {
            Message = "Hi @owner, it broke",
            Log = "line ```\n~~~~ not a fence end\nping @someone",
        });
        Assert.Contains("\n~~~~~\n", issue.Body);   // longer than the 4 tildes inside the log
        Assert.Contains("```", issue.Body);
        Assert.Contains("@\u200Dsomeone", issue.Body);
        Assert.Contains("@\u200Downer", issue.Body);
        Assert.DoesNotContain("@someone", issue.Body);
        Assert.DoesNotContain("@owner", issue.Body);
        Assert.True(issue.Body.Length <= FeedbackIssue.MaxBody + 100);
    }

    [Fact]
    public void Full_size_log_and_message_still_fit_in_one_issue()
    {
        var issue = FeedbackIssue.Compose(Base("problem") with
        {
            Message = new string('m', 4000), Log = new string('l', 65536),
        });
        Assert.True(issue.Body.Length < 65536);
    }

    [Fact]
    public void Group_keys_follow_the_rules()
    {
        var report = FeedbackIssue.Compose(Base("app-report") with
        {
            ProductId = "9NKSQGP7F2NH", Reason = "wont-install", ErrorCode = "0x1",
        });
        Assert.Equal("report:9NKSQGP7F2NH:wont-install:0x1", report.GroupKey);
        Assert.EndsWith("<!-- danstore-group: report:9NKSQGP7F2NH:wont-install:0x1 -->\n", report.Body);

        var noCode = FeedbackIssue.Compose(Base("app-report") with { ProductId = "9NKSQGP7F2NH", Reason = "harmful" });
        Assert.Equal("report:9NKSQGP7F2NH:harmful:-", noCode.GroupKey);

        var suggestion = FeedbackIssue.Compose(Base("app-suggestion") with { AppName = " No tion " });
        Assert.Equal("suggest:notion", suggestion.GroupKey);
        Assert.DoesNotContain("Seen", suggestion.DetailsOnly());
        Assert.DoesNotContain("danstore-group", suggestion.DetailsOnly());
    }

    [Fact]
    public void Ideas_have_no_group_key()
    {
        Assert.Null(FeedbackIssue.Compose(Base("idea")).GroupKey);
        var problem = FeedbackIssue.Compose(Base("problem"));
        Assert.Null(problem.GroupKey);
        Assert.DoesNotContain("danstore-group", problem.Body);
    }

    [Fact]
    public void Multi_line_error_text_stays_inside_its_table_row()
    {
        var issue = FeedbackIssue.Compose(Base("problem") with { ErrorText = "line one\nline | two\r\n\r\n# heading" });
        Assert.Contains("| Error text | line one line \\| two  # heading |\n", issue.Body);
        var table = issue.Body[..issue.Body.IndexOf("**What they wrote**", StringComparison.Ordinal)];
        Assert.All(table.Split('\n', StringSplitOptions.RemoveEmptyEntries), l => Assert.StartsWith("|", l));
    }
}
