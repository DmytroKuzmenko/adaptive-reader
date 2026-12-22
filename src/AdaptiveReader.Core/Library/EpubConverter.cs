using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using HtmlAgilityPack;

namespace AdaptiveReader.Core.Library;

/// <summary>The result of converting an EPUB: canonical import text plus the metadata the import may use.</summary>
/// <param name="Text">Chapters as <c># Title</c> lines followed by blank-line separated paragraphs (MVP_SPEC S1a).</param>
/// <param name="Title">The <c>dc:title</c>, whitespace-collapsed and cut to the default title length; null when absent.</param>
/// <param name="Language">The primary subtag of <c>dc:language</c> in lower case (<c>de</c> for <c>de-DE</c>); null when absent.</param>
public sealed record EpubBook(string Text, string? Title, string? Language);

/// <summary>The file is not a readable EPUB (MVP_SPEC S1a, error code <c>epub_invalid</c>).</summary>
public sealed class EpubFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Converts an EPUB 2 or 3 file into the canonical import text defined in MVP_SPEC S1a, which then goes through
/// <see cref="DocumentImporter"/> exactly like pasted text. Pure apart from reading the stream.
/// </summary>
public static partial class EpubConverter
{
    /// <summary>Largest uncompressed size accepted for one entry; protects against zip bombs.</summary>
    public const long MaxEntryBytes = 32L * 1024 * 1024;

    private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "body", "dd", "div", "dl", "dt", "figcaption", "figure",
        "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre",
        "section", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul",
    };

    private static readonly HashSet<string> SkippedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "script", "style", "title", "svg", "math", "img", "audio", "video", "object", "iframe",
    };

    public static EpubBook Convert(Stream epub)
    {
        ZipArchive archive;
        try
        {
            archive = new ZipArchive(epub, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IOException)
        {
            // Too short or not a ZIP: the archive reader reports these with different exception types.
            throw new EpubFormatException("The file is not a ZIP archive.", ex);
        }

        using (archive)
        {
            try
            {
                return Convert(archive);
            }
            catch (InvalidDataException ex)
            {
                throw new EpubFormatException("The archive is damaged.", ex);
            }
            catch (XmlException ex)
            {
                throw new EpubFormatException("A package document is not well-formed XML.", ex);
            }
        }
    }

    private static EpubBook Convert(ZipArchive archive)
    {
        var packagePath = FindPackagePath(archive);
        var package = LoadXml(archive, packagePath);
        var packageDirectory = DirectoryOf(packagePath);

        var manifest = Elements(package.Root, "manifest").SelectMany(m => Elements(m, "item"))
            .Select(item => new ManifestItem(
                Attr(item, "id") ?? string.Empty,
                Resolve(packageDirectory, Attr(item, "href") ?? string.Empty),
                Attr(item, "media-type") ?? string.Empty,
                Attr(item, "properties") ?? string.Empty))
            .Where(item => item.Id.Length > 0)
            .GroupBy(item => item.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var spine = Elements(package.Root, "spine").FirstOrDefault()
            ?? throw new EpubFormatException("The package has no spine.");
        var chapters = Elements(spine, "itemref")
            .Where(itemref => !string.Equals(Attr(itemref, "linear"), "no", StringComparison.OrdinalIgnoreCase))
            .Select(itemref => manifest.GetValueOrDefault(Attr(itemref, "idref") ?? string.Empty))
            .OfType<ManifestItem>()
            .Where(item => item.MediaType is "application/xhtml+xml" or "text/html")
            .ToList();
        if (chapters.Count == 0)
        {
            throw new EpubFormatException("The spine contains no text documents.");
        }

        RejectEncryptedContent(archive, chapters);

        var metadata = Elements(package.Root, "metadata").FirstOrDefault();
        var tableOfContents = ReadTableOfContents(archive, manifest.Values, Attr(spine, "toc"), manifest);

        var blocks = new List<Block>();
        var length = 0;
        foreach (var chapter in chapters)
        {
            var entry = archive.GetEntry(chapter.Path);
            if (entry is null)
            {
                continue; // A spine item without a file: skip it rather than reject the whole book.
            }

            var before = blocks.Count;
            AppendDocument(blocks, ReadText(entry), tableOfContents.ForDocument(chapter.Path));
            length += blocks.Skip(before).Sum(b => b.Text.Length + 2);
            if (length > DocumentLimits.MaxTextLength)
            {
                break; // Already too long; the importer rejects it. No need to keep reading.
            }
        }

        var title = CollapseWhitespace(Elements(metadata, "title").FirstOrDefault()?.Value);
        if (title is { Length: > DocumentLimits.DefaultTitleLength })
        {
            title = title[..DocumentLimits.DefaultTitleLength].TrimEnd();
        }

        var language = CollapseWhitespace(Elements(metadata, "language").FirstOrDefault()?.Value)
            ?.Split('-', '_')[0].ToLowerInvariant();

        return new EpubBook(Render(blocks), string.IsNullOrEmpty(title) ? null : title, string.IsNullOrEmpty(language) ? null : language);
    }

    // --- Chapters --------------------------------------------------------------------------------------------------

    /// <summary>A paragraph, or a chapter title that becomes a <c># Title</c> line (a section boundary in S2).</summary>
    private sealed record Block(string Text, bool IsHeading);

    /// <summary>
    /// Headings without text before the next heading (cover pages, image-only chapters) are dropped, so every
    /// emitted title is followed by at least one paragraph.
    /// </summary>
    private static string Render(List<Block> blocks)
    {
        var kept = blocks.Where((block, i) =>
            !block.IsHeading || (i + 1 < blocks.Count && !blocks[i + 1].IsHeading));
        return string.Join("\n\n", kept.Select(b => b.IsHeading ? "# " + b.Text : b.Text));
    }

    /// <summary>
    /// Appends one spine document. Sections start where the table of contents points: at the start of the document
    /// (an entry without a fragment) and at every element whose <c>id</c> is an entry's fragment, so a book that keeps
    /// all chapters in one file still gets one section per chapter. A document the table of contents does not
    /// mention at all takes its first h1–h3 as the title; one that is only targeted by fragments has no title at its
    /// start and continues the previous section until the first targeted element.
    /// </summary>
    private static void AppendDocument(List<Block> blocks, string html, DocumentToc toc)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var root = (HtmlNode?)document.DocumentNode.SelectSingleNode("//body") ?? document.DocumentNode;

        var walker = new Walker(blocks, toc.Anchors);
        var startTitle = toc.StartTitle;
        var firstHeading = root.SelectSingleNode(".//*[self::h1 or self::h2 or self::h3]");
        if (string.IsNullOrEmpty(startTitle) && toc.Anchors.Count == 0 && firstHeading is not null)
        {
            startTitle = TextOf(firstHeading);
        }

        if (!string.IsNullOrEmpty(startTitle))
        {
            blocks.Add(new Block(startTitle, IsHeading: true));
            // The heading that repeats the title is not repeated as a paragraph.
            if (firstHeading is not null && SameTitle(TextOf(firstHeading), startTitle))
            {
                walker.Skip(firstHeading);
            }
        }

        walker.Walk(root);
        walker.Flush();
    }

    private sealed class Walker(List<Block> blocks, IReadOnlyDictionary<string, string> anchors)
    {
        private readonly HashSet<HtmlNode> _skipped = [];
        private readonly HashSet<string> _usedAnchors = new(StringComparer.Ordinal);
        private readonly List<string> _lines = [];
        private readonly StringBuilder _line = new();

        public void Skip(HtmlNode node) => _skipped.Add(node);

        public void Walk(HtmlNode node)
        {
            foreach (var child in node.ChildNodes)
            {
                if (_skipped.Contains(child))
                {
                    continue;
                }

                switch (child.NodeType)
                {
                    case HtmlNodeType.Text:
                        _line.Append(HtmlEntity.DeEntitize(((HtmlTextNode)child).Text));
                        break;
                    case HtmlNodeType.Element when SkippedElements.Contains(child.Name) || IsNoteReference(child):
                        break;
                    case HtmlNodeType.Element when child.Name.Equals("br", StringComparison.OrdinalIgnoreCase):
                        LineBreak();
                        break;
                    case HtmlNodeType.Element when IsHeadingElement(child) && TargetedTitle(child, includeDescendants: true) is { } title:
                        // `<h2 id="ch1">I.</h2>` or `<h2><a id="ch1"/>I.</h2>`: a chapter starts here.
                        StartSection(title);
                        if (!SameTitle(TextOf(child), title))
                        {
                            Walk(child);
                            Flush();
                        }

                        break;
                    case HtmlNodeType.Element:
                        if (TargetedTitle(child, includeDescendants: false) is { } anchorTitle)
                        {
                            StartSection(anchorTitle);
                        }

                        var block = BlockElements.Contains(child.Name);
                        if (block)
                        {
                            Flush();
                        }

                        Walk(child);
                        if (block)
                        {
                            Flush();
                        }

                        break;
                }
            }
        }

        public void Flush()
        {
            LineBreak();
            var lines = _lines.Select(l => CollapseWhitespace(Clean(l)) ?? string.Empty).Where(l => l.Length > 0).ToList();
            _lines.Clear();
            if (lines.Count > 0)
            {
                blocks.Add(new Block(string.Join("\n", lines), IsHeading: false));
            }
        }

        private void LineBreak()
        {
            _lines.Add(_line.ToString());
            _line.Clear();
        }

        private void StartSection(string title)
        {
            Flush();
            blocks.Add(new Block(title, IsHeading: true));
        }

        /// <summary>The title of the first not yet used table-of-contents fragment on this element (or inside it).</summary>
        private string? TargetedTitle(HtmlNode element, bool includeDescendants)
        {
            if (anchors.Count == 0)
            {
                return null;
            }

            var candidates = includeDescendants ? element.DescendantsAndSelf() : [element];
            foreach (var node in candidates)
            {
                var id = node.NodeType == HtmlNodeType.Element ? node.GetAttributeValue("id", string.Empty) : string.Empty;
                if (id.Length > 0 && anchors.TryGetValue(id, out var title) && _usedAnchors.Add(id))
                {
                    return title;
                }
            }

            return null;
        }
    }

    private static bool IsHeadingElement(HtmlNode node) =>
        node.Name.Length == 2 && node.Name[0] is 'h' or 'H' && node.Name[1] is >= '1' and <= '6';

    /// <summary>The visible text of an element, with <c>br</c> as a space (InnerText would glue the words together).</summary>
    private static string? TextOf(HtmlNode node)
    {
        var text = new StringBuilder();
        foreach (var descendant in node.Descendants())
        {
            if (descendant.NodeType == HtmlNodeType.Text)
            {
                text.Append(HtmlEntity.DeEntitize(((HtmlTextNode)descendant).Text));
            }
            else if (descendant.Name.Equals("br", StringComparison.OrdinalIgnoreCase))
            {
                text.Append(' ');
            }
        }

        return CollapseWhitespace(Clean(text.ToString()));
    }

    private static bool SameTitle(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Footnote markers (<c>epub:type="noteref"</c>) would put stray numbers into sentences.</summary>
    private static bool IsNoteReference(HtmlNode node) =>
        node.Name.Equals("a", StringComparison.OrdinalIgnoreCase)
        && node.GetAttributeValue("epub:type", string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains("noteref", StringComparer.OrdinalIgnoreCase);

    // --- Table of contents -----------------------------------------------------------------------------------------

    private sealed record DocumentToc(string? StartTitle, IReadOnlyDictionary<string, string> Anchors);

    /// <summary>Entries of the EPUB 3 nav document or the EPUB 2 NCX, by content document; the first entry per target wins.</summary>
    private sealed class TableOfContents
    {
        private readonly Dictionary<string, string> _starts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, string>> _anchors = new(StringComparer.Ordinal);

        public bool IsEmpty => _starts.Count == 0 && _anchors.Count == 0;

        public void Add(string directory, string? href, string? label)
        {
            var title = CollapseWhitespace(Clean(label));
            if (string.IsNullOrEmpty(href) || string.IsNullOrEmpty(title))
            {
                return;
            }

            var hash = href.IndexOf('#', StringComparison.Ordinal);
            var path = Resolve(directory, hash < 0 ? href : href[..hash]);
            var fragment = hash < 0 ? string.Empty : Uri.UnescapeDataString(href[(hash + 1)..]);
            if (fragment.Length == 0)
            {
                _starts.TryAdd(path, title);
                return;
            }

            if (!_anchors.TryGetValue(path, out var anchors))
            {
                _anchors[path] = anchors = new Dictionary<string, string>(StringComparer.Ordinal);
            }

            anchors.TryAdd(fragment, title);
        }

        public DocumentToc ForDocument(string path) => new(
            _starts.GetValueOrDefault(path),
            _anchors.TryGetValue(path, out var anchors) ? anchors : new Dictionary<string, string>());
    }

    private static TableOfContents ReadTableOfContents(
        ZipArchive archive,
        IEnumerable<ManifestItem> items,
        string? ncxId,
        Dictionary<string, ManifestItem> manifest)
    {
        var nav = items.FirstOrDefault(i => i.Properties.Split(' ').Contains("nav"));
        if (nav is not null && archive.GetEntry(nav.Path) is { } navEntry)
        {
            var toc = new TableOfContents();
            var document = new HtmlDocument();
            document.LoadHtml(ReadText(navEntry));
            var navs = document.DocumentNode.SelectNodes("//nav")?.ToList() ?? [];
            var tocNav = navs.FirstOrDefault(n => n.GetAttributeValue("epub:type", string.Empty).Contains("toc", StringComparison.OrdinalIgnoreCase))
                ?? navs.FirstOrDefault();
            foreach (var link in tocNav?.SelectNodes(".//a[@href]") ?? Enumerable.Empty<HtmlNode>())
            {
                toc.Add(DirectoryOf(nav.Path), HtmlEntity.DeEntitize(link.GetAttributeValue("href", string.Empty)), HtmlEntity.DeEntitize(link.InnerText));
            }

            if (!toc.IsEmpty)
            {
                return toc;
            }
        }

        var ncxToc = new TableOfContents();
        var ncx = (ncxId is not null ? manifest.GetValueOrDefault(ncxId) : null)
            ?? items.FirstOrDefault(i => i.MediaType == "application/x-dtbncx+xml");
        if (ncx is not null && archive.GetEntry(ncx.Path) is not null)
        {
            // navMap only: the pageList (page numbers) is not a table of contents.
            var navMap = LoadXml(archive, ncx.Path).Descendants().FirstOrDefault(e => e.Name.LocalName == "navMap");
            foreach (var point in navMap?.Descendants().Where(e => e.Name.LocalName == "navPoint") ?? [])
            {
                var label = Elements(point, "navLabel").SelectMany(l => Elements(l, "text")).FirstOrDefault()?.Value;
                var src = Elements(point, "content").Select(c => Attr(c, "src")).FirstOrDefault();
                ncxToc.Add(DirectoryOf(ncx.Path), src, label);
            }
        }

        return ncxToc;
    }

    // --- Container, encryption, and file access --------------------------------------------------------------------

    private static string FindPackagePath(ZipArchive archive)
    {
        if (archive.GetEntry("META-INF/container.xml") is null)
        {
            throw new EpubFormatException("META-INF/container.xml is missing.");
        }

        var rootFile = LoadXml(archive, "META-INF/container.xml").Descendants()
            .Where(e => e.Name.LocalName == "rootfile")
            .Select(e => Attr(e, "full-path"))
            .FirstOrDefault(p => !string.IsNullOrEmpty(p));
        if (rootFile is null || archive.GetEntry(Resolve(string.Empty, rootFile)) is null)
        {
            throw new EpubFormatException("The package document is missing.");
        }

        return Resolve(string.Empty, rootFile);
    }

    /// <summary>
    /// DRM-protected books list their content documents in META-INF/encryption.xml. Obfuscated fonts are listed
    /// there too, which is harmless, so only encrypted text documents reject the book.
    /// </summary>
    private static void RejectEncryptedContent(ZipArchive archive, List<ManifestItem> chapters)
    {
        if (archive.GetEntry("META-INF/encryption.xml") is null)
        {
            return;
        }

        var encrypted = LoadXml(archive, "META-INF/encryption.xml").Descendants()
            .Where(e => e.Name.LocalName == "CipherReference")
            .Select(e => Resolve(string.Empty, Attr(e, "URI") ?? string.Empty))
            .ToHashSet(StringComparer.Ordinal);
        if (chapters.Any(c => encrypted.Contains(c.Path)))
        {
            throw new EpubFormatException("The book is encrypted (DRM).");
        }
    }

    private static XDocument LoadXml(ZipArchive archive, string path)
    {
        var entry = archive.GetEntry(path) ?? throw new EpubFormatException($"{path} is missing.");
        // No DTD processing and no resolver: package documents never need them, and they are an XXE vector.
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(ReadText(entry)), settings);
        return XDocument.Load(reader);
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
        {
            throw new EpubFormatException($"{entry.FullName} is too large.");
        }

        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            // The declared length can lie; count what is actually inflated.
            if (buffer.Length + read > MaxEntryBytes)
            {
                throw new EpubFormatException($"{entry.FullName} is too large.");
            }

            buffer.Write(chunk, 0, read);
        }

        buffer.Position = 0;
        using var text = new StreamReader(buffer, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return text.ReadToEnd();
    }

    /// <summary>Resolves an href relative to a directory inside the archive (percent-decoded, <c>..</c> applied).</summary>
    public static string Resolve(string directory, string href)
    {
        var parts = new List<string>();
        foreach (var segment in (directory + Uri.UnescapeDataString(href)).Replace('\\', '/').Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }

                continue;
            }

            parts.Add(segment);
        }

        return string.Join('/', parts);
    }

    private static string DirectoryOf(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..(slash + 1)];
    }

    private static IEnumerable<XElement> Elements(XElement? parent, string localName) =>
        parent?.Elements().Where(e => e.Name.LocalName == localName) ?? [];

    private static string? Attr(XElement element, string localName) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    /// <summary>Soft hyphens and zero-width characters are layout hints that would split words in the reader.</summary>
    private static string? Clean(string? value) => value is null ? null : InvisibleCharacters().Replace(value, string.Empty);

    private static string? CollapseWhitespace(string? value) =>
        value is null ? null : Whitespace().Replace(value, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex("[­​‌‍⁠﻿]")]
    private static partial Regex InvisibleCharacters();

    private sealed record ManifestItem(string Id, string Path, string MediaType, string Properties);
}
