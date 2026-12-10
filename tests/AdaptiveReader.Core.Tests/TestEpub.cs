using System.IO.Compression;
using System.Text;

namespace AdaptiveReader.Tests.Shared;

/// <summary>
/// Builds small synthetic EPUB files in memory for tests (DECISIONS D13: no downloaded books in the repository).
/// Shared with the API tests as a linked file.
/// </summary>
public sealed class TestEpub
{
    private readonly List<(string Id, string Href, string Body, bool Linear)> _chapters = [];
    private readonly List<(string Href, string Title)> _toc = [];
    private readonly Dictionary<string, string> _extraFiles = [];

    public string? Title { get; set; } = "A Synthetic Book";

    public string? Language { get; set; } = "en";

    /// <summary><c>nav</c> (EPUB 3 nav document), <c>ncx</c> (EPUB 2), or <c>none</c>.</summary>
    public string TocKind { get; set; } = "nav";

    /// <summary>Directory of the package document inside the archive.</summary>
    public string PackageDirectory { get; set; } = "OEBPS/";

    public TestEpub Chapter(string href, string bodyHtml, string? tocTitle = null, bool linear = true)
    {
        _chapters.Add(($"c{_chapters.Count}", href, bodyHtml, linear));
        if (tocTitle is not null)
        {
            _toc.Add((href, tocTitle));
        }

        return this;
    }

    /// <summary>An extra table-of-contents entry, for example one pointing at a fragment inside a chapter file.</summary>
    public TestEpub TocEntry(string href, string title)
    {
        _toc.Add((href, title));
        return this;
    }

    public TestEpub File(string path, string content)
    {
        _extraFiles[path] = content;
        return this;
    }

    public byte[] Build()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
            Add(zip, "META-INF/container.xml", $"""
                <?xml version="1.0"?>
                <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
                  <rootfiles><rootfile full-path="{PackageDirectory}content.opf" media-type="application/oebps-package+xml"/></rootfiles>
                </container>
                """);

            var manifest = new StringBuilder();
            var spine = new StringBuilder();
            foreach (var (id, href, body, linear) in _chapters)
            {
                manifest.Append($"""<item id="{id}" href="{href}" media-type="application/xhtml+xml"/>""").Append('\n');
                spine.Append($"""<itemref idref="{id}"{(linear ? "" : " linear=\"no\"")}/>""").Append('\n');
                Add(zip, PackageDirectory + Uri.UnescapeDataString(href), $"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                    <head><title>ignored head title</title><style>p {"{"} margin: 0 {"}"}</style></head>
                    <body>{body}</body>
                    </html>
                    """);
            }

            var spineToc = string.Empty;
            if (TocKind == "nav")
            {
                manifest.Append("""<item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>""");
                var links = string.Concat(_toc.Select(t => $"""<li><a href="{t.Href}">{t.Title}</a></li>"""));
                Add(zip, PackageDirectory + "nav.xhtml", $"""
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><body>
                    <nav epub:type="landmarks"><ol><li><a href="{_chapters.LastOrDefault().Href}">Landmark only</a></li></ol></nav>
                    <nav epub:type="toc"><ol>{links}</ol></nav>
                    </body></html>
                    """);
            }
            else if (TocKind == "ncx")
            {
                manifest.Append("""<item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>""");
                spineToc = " toc=\"ncx\"";
                var points = string.Concat(_toc.Select((t, i) =>
                    $"""<navPoint id="p{i}" playOrder="{i + 1}"><navLabel><text>{t.Title}</text></navLabel><content src="{t.Href}"/></navPoint>"""));
                Add(zip, PackageDirectory + "toc.ncx", $"""
                    <?xml version="1.0"?>
                    <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1"><navMap>{points}</navMap>
                    <pageList><pageTarget id="pg5" type="normal" value="5"><navLabel><text>5</text></navLabel><content src="{_chapters.FirstOrDefault().Href}#page5"/></pageTarget></pageList></ncx>
                    """);
            }

            var title = Title is null ? string.Empty : $"<dc:title>{Title}</dc:title>";
            var language = Language is null ? string.Empty : $"<dc:language>{Language}</dc:language>";
            Add(zip, PackageDirectory + "content.opf", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">{title}{language}</metadata>
                  <manifest>{manifest}</manifest>
                  <spine{spineToc}>{spine}</spine>
                </package>
                """);

            foreach (var (path, content) in _extraFiles)
            {
                Add(zip, path, content);
            }
        }

        return buffer.ToArray();
    }

    private static void Add(ZipArchive zip, string path, string content, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var stream = zip.CreateEntry(path, level).Open();
        stream.Write(Encoding.UTF8.GetBytes(content));
    }
}
