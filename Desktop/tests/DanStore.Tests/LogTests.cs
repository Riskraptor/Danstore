using System.Net.Sockets;
using DanStore.Core;

namespace DanStore.Tests;

public class LogTests
{
    [Fact]
    public void A_failure_is_logged_with_what_caused_it()
    {
        var ex = new HttpRequestException(HttpRequestError.SecureConnectionError, "An error occurred while sending the request.",
            new IOException("Received an unexpected EOF", new SocketException((int)SocketError.ConnectionReset)));

        var line = Log.Causes(ex);

        Assert.StartsWith("HttpRequestException (SecureConnectionError): An error occurred", line);
        Assert.Contains("<- IOException (0x80131620): Received an unexpected EOF", line);
        Assert.Contains("<- SocketException (ConnectionReset)", line);
    }

    [Fact]
    public void A_status_code_is_part_of_it()
    {
        var line = Log.Causes(new HttpRequestException("Bad", null, System.Net.HttpStatusCode.BadGateway));
        Assert.StartsWith("HttpRequestException (Unknown, 502): Bad", line);
    }

    [Fact]
    public void Running_out_of_time_is_said_in_words_and_on_one_line()
    {
        // The shipped app has only the names of the system's texts.
        var line = Log.Causes(new IOException("No answer.\r\nTry later.", new TaskCanceledException("TaskCanceledException_ctor_DefaultMessage")));
        Assert.Equal("IOException (0x80131620): No answer. Try later. <- TaskCanceledException: it took too long, or was stopped", line);
    }
}
