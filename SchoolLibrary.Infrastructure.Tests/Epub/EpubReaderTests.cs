using System.Text;
using SchoolLibrary.Application.Common.Exceptions;
using SchoolLibrary.Infrastructure.Epub;
using Xunit;

namespace SchoolLibrary.Infrastructure.Tests.Epub;

public class EpubReaderTests
{
    [Fact]
    public void ReadsCyrillicBookWithTwoChaptersAndEmbeddedImage()
    {
        var book = EpubReader.Read(EpubFixture.Book());
        Assert.Equal("Училищни истории", book.Title);
        Assert.Equal(2, book.Chapters.Count);
        Assert.Equal("Първа глава", book.Chapters[0].Title);
        Assert.Contains("data:image/png;base64,", book.Chapters[0].Html);
        Assert.Contains("Заедно", book.Chapters[1].Html);
    }

    [Theory]
    [InlineData("mimetype")]
    [InlineData("META-INF/container.xml")]
    [InlineData("OEBPS/book.opf")]
    [InlineData("OEBPS/one.xhtml")]
    public void RejectsMissingRequiredContent(string path) =>
        Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(files => files.Remove(path))));

    [Theory]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("C:/absolute")]
    [InlineData("OEBPS/../escape")]
    [InlineData("OEBPS\\escape")]
    [InlineData("%2e%2e/escape")]
    public void RejectsUnsafeArchivePaths(string path) =>
        Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(files => files[path] = [])));

    [Fact]
    public void RejectsCorruptArchive() => Assert.Throws<ValidationException>(() => EpubReader.Read([1, 2, 3]));

    [Fact]
    public void RejectsWrongMimetype() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f => f["mimetype"] = Encoding.UTF8.GetBytes("application/zip"))));

    [Fact]
    public void RejectsDrm() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f => f["META-INF/encryption.xml"] = [])));

    [Fact]
    public void RejectsFixedLayout() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f =>
        f["OEBPS/book.opf"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f["OEBPS/book.opf"]).Replace("<metadata ", "<metadata ").Replace("</metadata>", "<meta property=\"rendition:layout\">pre-paginated</meta></metadata>")))));

    [Fact]
    public void RejectsExternalEntities() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f =>
        f["OEBPS/one.xhtml"] = Encoding.UTF8.GetBytes("<!DOCTYPE html [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><html><body>&x;</body></html>"))));

    [Fact]
    public void RejectsOversizedCompressedUpload() => Assert.Throws<ValidationException>(() => EpubReader.Read(new byte[EpubReader.MaxUploadBytes + 1]));

    [Fact]
    public void RejectsZipBombEntry() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f => f["bomb"] = new byte[8 * 1024 * 1024 + 1])));

    [Fact]
    public void RejectsExcessiveEntries() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f => { for (var i = 0; i < EpubReader.MaxEntries; i++) f[$"empty-{i}"] = []; })));

    [Fact]
    public void RejectsDeepXml() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f =>
        f["OEBPS/one.xhtml"] = Encoding.UTF8.GetBytes("<html><body>" + string.Concat(Enumerable.Repeat("<div>", 70)) + "текст" + string.Concat(Enumerable.Repeat("</div>", 70)) + "</body></html>"))));

    [Fact]
    public void StripsScriptsCssExternalRequestsAndActiveContent()
    {
        var book = EpubReader.Read(EpubFixture.Book(f => f["OEBPS/one.xhtml"] = Encoding.UTF8.GetBytes("""
            <html><body onload="alert(1)"><h1>Безопасна глава</h1><script>alert('script')</script><style>@import 'https://evil.invalid/css';</style><iframe src="https://evil.invalid/frame"/><img src="https://evil.invalid/pixel"/><img src="image.png" onerror="alert(2)"/><a href="javascript:alert(3)">Текст</a><div style="background:url(https://evil.invalid/bg)">Четене</div><meta http-equiv="refresh" content="0;url=https://evil.invalid"/><svg><script>alert(4)</script></svg></body></html>
            """)));
        var html = book.Chapters[0].Html;
        foreach (var forbidden in new[] { "script", "onload", "onerror", "href=", "style=", "iframe", "evil.invalid", "<svg", "http-equiv" }) Assert.DoesNotContain(forbidden, html);
        Assert.Contains("data:image/png", html);
        Assert.Contains("Четене", html);
    }

    [Fact]
    public void RejectsExpansionLimitAcrossIndividuallySmallEntries() => Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f =>
    { for (var i = 0; i < 17; i++) f[$"large-{i}"] = new byte[8 * 1024 * 1024]; })));
    [Fact]
    public void ReadsEpub2XhtmlDoctypeWithoutFetchingItsExternalDtd()
    {
        var book = EpubReader.Read(EpubFixture.Book(f => {
            f["OEBPS/book.opf"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f["OEBPS/book.opf"]).Replace("version=\"3.0\"", "version=\"2.0\""));
            f["OEBPS/one.xhtml"] = Encoding.UTF8.GetBytes("<!DOCTYPE html PUBLIC '-//W3C//DTD XHTML 1.1//EN' 'https://external.invalid/xhtml11.dtd'>" + Encoding.UTF8.GetString(f["OEBPS/one.xhtml"]));
        }));
        Assert.Equal(2, book.Chapters.Count);
    }

    [Theory]
    [InlineData("<spine>", "<spine><!--")]
    [InlineData("version=\"3.0\"", "version=\"4.0\"")]
    [InlineData("href=\"one.xhtml\"", "href=\"https://external.invalid/book.xhtml\"")]
    [InlineData("href=\"one.xhtml\"", "href=\"../../outside.xhtml\"")]
    public void RejectsMalformedOrUnsupportedPackage(string from, string to) =>
        Assert.Throws<ValidationException>(() => EpubReader.Read(EpubFixture.Book(f => f["OEBPS/book.opf"] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f["OEBPS/book.opf"]).Replace(from, to)))));

}
