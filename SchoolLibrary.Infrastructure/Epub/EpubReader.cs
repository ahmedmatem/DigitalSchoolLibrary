using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using SchoolLibrary.Application.Common.Exceptions;
using SchoolLibrary.Application.DTOs.ResourceDTOs;

namespace SchoolLibrary.Infrastructure.Epub;

/// <summary>Bounded EPUB 2/3 reader. Outputs a small, inert XHTML subset, never original active HTML/CSS.</summary>
public static class EpubReader
{
    public const long MaxUploadBytes = 50L * 1024 * 1024;
    public const long MaxExpandedBytes = 128L * 1024 * 1024;
    public const int MaxEntries = 2048;
    private const int MaxEntryBytes = 8 * 1024 * 1024;
    private const int MaxXmlBytes = 4 * 1024 * 1024;
    private const int MaxHtmlCharacters = 16 * 1024 * 1024;
    private const string Invalid = "Невалиден или повреден EPUB файл. Проверете структурата на книгата.";
    private const string Unsupported = "Поддържат се EPUB 2/3 книги без DRM с адаптивно оформление (reflowable).";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private static readonly HashSet<string> Tags = new(StringComparer.Ordinal)
    { "p", "div", "section", "article", "h1", "h2", "h3", "h4", "h5", "h6", "span", "em", "strong", "b", "i", "u", "s", "blockquote", "pre", "code", "br", "hr", "ul", "ol", "li", "dl", "dt", "dd", "sup", "sub", "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "figure", "figcaption", "a" };
    private static readonly HashSet<string> Drop = new(StringComparer.OrdinalIgnoreCase)
    { "script", "style", "link", "iframe", "object", "embed", "form", "input", "button", "textarea", "select", "svg", "math", "audio", "video", "source", "base", "meta", "canvas" };

    public static bool IsEpub(string? key) => string.Equals(Path.GetExtension(key), ".epub", StringComparison.OrdinalIgnoreCase);

    public static EpubBookDto Read(byte[] data, CancellationToken cancellationToken = default)
    {
        if (data.Length > MaxUploadBytes) throw new ValidationException("EPUB файлът надвишава максималния размер от 50 MB.");
        try { return ReadCore(data, cancellationToken); }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or ArgumentException or IOException or OverflowException or NotSupportedException)
        { throw new ValidationException(Invalid); }
    }

    private static EpubBookDto ReadCore(byte[] data, CancellationToken ct)
    {
        ValidateDirectory(data);
        using var stream = new MemoryStream(data, false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count is 0 or > MaxEntries) throw new ValidationException("EPUB архивът съдържа твърде много файлове.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            // Symlinks and ambiguous/unsafe archive paths are never accepted or extracted.
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new ValidationException(Invalid);
            var path = EntryPath(entry.FullName);
            if (entry.Length > MaxEntryBytes || (total = checked(total + entry.Length)) > MaxExpandedBytes)
                throw new ValidationException("EPUB архивът надвишава допустимия разархивиран размер.");
            if (!entries.TryAdd(path, entry)) throw new ValidationException(Invalid);
        }
        if (entries.ContainsKey("META-INF/encryption.xml") || entries.ContainsKey("META-INF/rights.xml"))
            throw new ValidationException(Unsupported);

        byte[] Bytes(string path, int limit = MaxEntryBytes)
        {
            ct.ThrowIfCancellationRequested();
            if (!entries.TryGetValue(path, out var entry) || entry.Length > limit) throw new ValidationException(Invalid);
            using var input = entry.Open(); using var output = new MemoryStream();
            var buffer = new byte[8192]; int n;
            while ((n = input.Read(buffer)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                if (output.Length + n > limit || output.Length + n > entry.Length) throw new ValidationException(Invalid);
                output.Write(buffer, 0, n);
            }
            if (output.Length != entry.Length) throw new ValidationException(Invalid);
            return output.ToArray();
        }
        XDocument Xml(string path) => ParseXml(Bytes(path, MaxXmlBytes));
        if (Encoding.ASCII.GetString(Bytes("mimetype", 64)) != "application/epub+zip") throw new ValidationException(Invalid);
        XNamespace containerNs = "urn:oasis:names:tc:opendocument:xmlns:container";
        var container = Xml("META-INF/container.xml");
        if (container.Root?.Name != containerNs + "container") throw new ValidationException(Invalid);
        var rootfile = container.Descendants(containerNs + "rootfile").FirstOrDefault(n => (string?)n.Attribute("media-type") == "application/oebps-package+xml");
        var packagePath = Resolve("", (string?)rootfile?.Attribute("full-path") ?? "");
        var package = Xml(packagePath);
        if (package.Root?.Name != Opf + "package") throw new ValidationException(Invalid);
        var version = (string?)package.Root.Attribute("version");
        if (version is not ("2.0" or "3.0")) throw new ValidationException(Unsupported);
        if (package.Descendants(Opf + "meta").Any(n => ((string?)n.Attribute("property"))?.Contains("rendition:layout") == true && n.Value.Trim() == "pre-paginated") ||
            package.Descendants(Opf + "itemref").Any(n => ((string?)n.Attribute("properties"))?.Contains("pre-paginated") == true)) throw new ValidationException(Unsupported);
        if (package.Descendants(Opf + "meta").Any(n => (string?)n.Attribute("name") == "fixed-layout" && (string?)n.Attribute("content") == "true"))
            throw new ValidationException(Unsupported);
        var manifest = new Dictionary<string, (string Path, string Media)>();
        var byPath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in package.Root.Element(Opf + "manifest")?.Elements(Opf + "item") ?? [])
        {
            var id = (string?)item.Attribute("id") ?? "";
            var path = Resolve(packagePath, (string?)item.Attribute("href") ?? "");
            var media = (string?)item.Attribute("media-type") ?? "";
            if (id.Length == 0 || !entries.ContainsKey(path) || !manifest.TryAdd(id, (path, media))) throw new ValidationException(Invalid);
            byPath[path] = media;
        }
        var spine = package.Root.Element(Opf + "spine")?.Elements(Opf + "itemref").ToArray() ?? [];
        if (spine.Length is 0 or > 256) throw new ValidationException(Invalid);
        // Force bounded decompression of every entry, including unused assets, before accepting the upload.
        foreach (var path in entries.Keys) _ = Bytes(path);
        var chapters = new List<EpubChapterDto>(); int htmlSize = 0; long renderBudget = 0;
        foreach (var itemref in spine)
        {
            if ((string?)itemref.Attribute("linear") == "no") continue;
            if (!manifest.TryGetValue((string?)itemref.Attribute("idref") ?? "", out var item)) throw new ValidationException(Invalid);
            if (item.Media != "application/xhtml+xml") throw new ValidationException(Unsupported);
            var document = Xml(item.Path);
            if (document.Root?.Name.LocalName != "html") throw new ValidationException(Invalid);
            var body = document.Root.Elements().FirstOrDefault(n => n.Name.LocalName == "body") ?? throw new ValidationException(Invalid);
            var clean = new XElement("div");
            foreach (var node in body.Nodes()) Append(clean, node, item.Path);
            if (string.IsNullOrWhiteSpace(clean.Value) && !clean.Descendants("img").Any()) throw new ValidationException(Invalid);
            var title = document.Descendants().FirstOrDefault(n => n.Name.LocalName == "title")?.Value.Trim();
            if (string.IsNullOrWhiteSpace(title)) title = clean.Descendants().FirstOrDefault(n => n.Name.LocalName is "h1" or "h2")?.Value.Trim();
            var html = clean.ToString(SaveOptions.DisableFormatting);
            htmlSize = checked(htmlSize + html.Length);
            if (htmlSize > MaxHtmlCharacters) throw new ValidationException("EPUB съдържанието е твърде голямо за онлайн преглед.");
            if (string.IsNullOrWhiteSpace(title)) title = $"Глава {chapters.Count + 1}";
            chapters.Add(new EpubChapterDto(title[..Math.Min(title.Length, 200)], html));
        }
        if (chapters.Count == 0) throw new ValidationException(Invalid);
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        var bookTitle = package.Descendants(dc + "title").FirstOrDefault()?.Value.Trim() ?? "EPUB книга";
        return new EpubBookDto(bookTitle[..Math.Min(bookTitle.Length, 200)], chapters);

        void Charge(long count)
        {
            renderBudget += count;
            if (renderBudget > MaxHtmlCharacters) throw new ValidationException("EPUB съдържанието е твърде голямо за онлайн преглед.");
        }

        void Append(XElement parent, XNode node, string chapter)
        {
            ct.ThrowIfCancellationRequested();
            if (node is XText text) { Charge(text.Value.Length * 6L); parent.Add(new XText(text.Value)); return; }
            if (node is not XElement source) return;
            var tag = source.Name.LocalName.ToLowerInvariant();
            if (Drop.Contains(tag)) return;
            if (tag == "img")
            {
                var src = (string?)source.Attribute("src");
                if (string.IsNullOrEmpty(src) || src.Contains(':') || src.StartsWith('/')) return;
                string path;
                try { path = Resolve(chapter, src); } catch (ValidationException) { return; }
                if (!byPath.TryGetValue(path, out var media) || media is not ("image/png" or "image/jpeg" or "image/gif" or "image/webp")) return;
                var bytes = Bytes(path);
                if (!ImageSignature(bytes, media)) return;
                Charge(((bytes.LongLength + 2) / 3) * 4 + 128);
                parent.Add(new XElement("img", new XAttribute("src", $"data:{media};base64,{Convert.ToBase64String(bytes)}"), new XAttribute("alt", (string?)source.Attribute("alt") ?? "")));
                return;
            }
            if (!Tags.Contains(tag)) { foreach (var child in source.Nodes()) Append(parent, child, chapter); return; }
            // No author CSS, hrefs, IDs, event handlers, inline styles, forms or network-bearing attributes.
            Charge(64);
            var target = new XElement(tag == "a" ? "span" : tag);
            foreach (var child in source.Nodes()) Append(target, child, chapter);
            parent.Add(target);
        }
    }

    // Bound the central directory before ZipArchive allocates an object for every entry.
    // These limits do not need ZIP64 or multi-volume archives.
    private static void ValidateDirectory(byte[] data)
    {
        var end = -1;
        for (var i = data.Length - 22; i >= Math.Max(0, data.Length - 65557); i--)
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i, 4)) == 0x06054b50 &&
                i + 22 + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + 20, 2)) == data.Length) { end = i; break; }
        if (end < 0) throw new ValidationException(Invalid);
        int U16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
        uint U32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
        var count = U16(end + 10);
        if (count == ushort.MaxValue || U16(end + 4) != 0 || U16(end + 6) != 0)
            throw new ValidationException("EPUB ZIP64 и многотомни архиви не се поддържат.");
        if (data.Length < 58 || U32(0) != 0x04034b50 || U16(8) != 0 || U16(26) != 8 || U16(28) != 0 || Encoding.ASCII.GetString(data, 30, 8) != "mimetype")
            throw new ValidationException(Invalid);
        if (U16(end + 4) != 0 || U16(end + 6) != 0 || U16(end + 8) != count || count is 0 or > MaxEntries) throw new ValidationException(Invalid);
        long offset = U32(end + 16), size = U32(end + 12);
        if (offset + size != end) throw new ValidationException(Invalid);
        var cursor = (int)offset; var actual = 0; long expanded = 0;
        while (cursor < end)
        {
            if (cursor + 46 > end || U32(cursor) != 0x02014b50 || ++actual > MaxEntries || U16(cursor + 34) != 0) throw new ValidationException(Invalid);
            var length = U32(cursor + 24);
            if (length > MaxEntryBytes || (expanded += length) > MaxExpandedBytes || U32(cursor + 20) == uint.MaxValue) throw new ValidationException("EPUB архивът надвишава допустимия разархивиран размер.");
            cursor = checked(cursor + 46 + U16(cursor + 28) + U16(cursor + 30) + U16(cursor + 32));
        }
        if (cursor != end || actual != count) throw new ValidationException(Invalid);
    }

    private static XDocument ParseXml(byte[] bytes)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes, MaxCharactersFromEntities = 0 };
        using (var probe = XmlReader.Create(new MemoryStream(bytes), settings))
        {
            int nodes = 0;
            while (probe.Read()) if (probe.Depth > 64 || ++nodes > 100_000) throw new ValidationException(Invalid);
        }
        using var reader = XmlReader.Create(new MemoryStream(bytes), settings);
        return XDocument.Load(reader);
    }

    private static string EntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\\') || path.Contains(':') || path.Contains('\0') || path.Contains('%') || path.Split('/').Any(s => s is "." or "..")) throw new ValidationException(Invalid);
        return path.TrimEnd('/');
    }

    private static string Resolve(string source, string reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.StartsWith('/') || reference.Contains(':') || reference.Contains('\\') || reference.Contains('?') || reference.Contains('#')) throw new ValidationException(Invalid);
        var decoded = Uri.UnescapeDataString(reference);
        if (decoded.StartsWith('/') || decoded.Contains(':') || decoded.Contains('\\') || decoded.Contains('\0') || decoded.Contains('%')) throw new ValidationException(Invalid);
        var result = source.Split('/').SkipLast(1).Where(x => x.Length > 0).ToList();
        foreach (var part in decoded.Split('/'))
        {
            if (part is "." or "") continue;
            if (part == "..") { if (result.Count == 0) throw new ValidationException(Invalid); result.RemoveAt(result.Count - 1); }
            else result.Add(part);
        }
        if (result.Count == 0) throw new ValidationException(Invalid);
        return string.Join('/', result);
    }

    private static bool ImageSignature(byte[] b, string type) => type switch
    {
        "image/png" => b.Length >= 8 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        "image/jpeg" => b.Length >= 3 && b[0] == 255 && b[1] == 216 && b[2] == 255,
        "image/gif" => b.Length >= 6 && (Encoding.ASCII.GetString(b, 0, 6) is "GIF87a" or "GIF89a"),
        "image/webp" => b.Length >= 12 && Encoding.ASCII.GetString(b, 0, 4) == "RIFF" && Encoding.ASCII.GetString(b, 8, 4) == "WEBP",
        _ => false
    };
}
