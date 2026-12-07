using System.IO.Compression;
using System.Text;

namespace SchoolLibrary.Infrastructure.Tests.Epub;

public static class EpubFixture
{
    public static byte[] Book(Action<Dictionary<string, byte[]>>? change = null)
    {
        static byte[] B(string value) => Encoding.UTF8.GetBytes(value);
        var files = new Dictionary<string, byte[]>
        {
            ["mimetype"] = B("application/epub+zip"),
            ["META-INF/container.xml"] = B("""
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0"><rootfiles><rootfile full-path="OEBPS/book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>
                """),
            ["OEBPS/book.opf"] = B("""
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>Училищни истории</dc:title><dc:language>bg</dc:language><dc:identifier id="id">test-book</dc:identifier></metadata><manifest><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/><item id="two" href="two.xhtml" media-type="application/xhtml+xml"/><item id="picture" href="image.png" media-type="image/png"/></manifest><spine><itemref idref="one"/><itemref idref="two"/></spine></package>
                """),
            ["OEBPS/one.xhtml"] = B("""
                <html xmlns="http://www.w3.org/1999/xhtml"><head><title>Първа глава</title></head><body><h1>Първа глава</h1><p>Добре дошли в училищната библиотека.</p><img src="image.png" alt="Илюстрация"/></body></html>
                """),
            ["OEBPS/two.xhtml"] = B("""
                <html xmlns="http://www.w3.org/1999/xhtml"><head><title>Втора глава</title></head><body><h1>Втора глава</h1><p>Заедно откриваме нови светове чрез книгите.</p></body></html>
                """),
            ["OEBPS/image.png"] = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAPAAAABgCAIAAACsUWiGAAABYklEQVR4nO3UPU4CURhAUYbYWbkNFsAuKK0sXZclFSW7YAEsY2zGaigoNVaYjBJvzinfT/Ll5eYN4zSvoGJ97wFgSYImRdCkCJoUQZMiaFIETYqgSRE0KYImRdCkCJoUQZMiaFIETcrDTy9sXw+/MUfJ6e3528rT4+c7v39cvm5tjvu/mOk/O+9ebj/shyZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpgiZF0KQImhRBkyJoUgRNiqBJETQpwzjN954BFuOHJkXQpAiaFEGTImhSBE2KoEkRNCmCJkXQpAiaFEGTImhSBE3KFYCiD3tYl8KVAAAAAElFTkSuQmCC")
        };
        change?.Invoke(files);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var (name, bytes) in files)
            {
                var entry = zip.CreateEntry(name, name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
                using var stream = entry.Open(); stream.Write(bytes);
            }
        return output.ToArray();
    }
}
