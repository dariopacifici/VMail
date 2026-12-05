using VMail.Services;
using Xunit;

namespace VMail.Tests;

public sealed class MailServiceTests
{
    [Fact]
    public void AppPasswordSpacesAreRemoved() =>
        Assert.Equal("abcdefghijklmnop", MailService.NormalizePassword(" abcd efgh\tijkl mnop "));

    [Fact]
    public void HtmlIsConvertedToReadableText()
    {
        const string html = "<html><head><style>p{color:red}</style><title>x</title></head>" +
                            "<body><p>Ciao&nbsp;Dario</p><div>Riga&amp;due</div><script>alert(1)</script></body></html>";

        var text = MailService.HtmlToText(html);

        Assert.Equal("Ciao Dario" + Environment.NewLine + "Riga&due", text);
    }
}
