using System.IO.Compression;
using System.Text;
using AdaptiveReader.Core.Library;
using AdaptiveReader.Tests.Shared;

namespace AdaptiveReader.Core.Tests;

/// <summary>MVP_SPEC S1a: EPUB → canonical import text.</summary>
public class EpubConverterTests
{
    private static EpubBook Convert(TestEpub epub) => EpubConverter.Convert(new MemoryStream(epub.Build()));

    private static EpubBook Convert(byte[] bytes) => EpubConverter.Convert(new MemoryStream(bytes));

    [Fact]
    public void Chapters_follow_the_spine_with_titles_from_the_nav_document()
    {
        var book = Convert(new TestEpub()
            .Chapter("two.xhtml", "<p>Second chapter text.</p>", "Chapter Two")
            .Chapter("one.xhtml", "<p>First chapter text.</p>", "Chapter One"));

        Assert.Equal("# Chapter Two\n\nSecond chapter text.\n\n# Chapter One\n\nFirst chapter text.", book.Text);
    }

    [Fact]
    public void Titles_come_from_the_ncx_in_an_epub_2_book()
    {
        var book = Convert(new TestEpub { TocKind = "ncx" }
            .Chapter("a.xhtml", "<p>Alpha.</p>", "Erstes Kapitel")
            .Chapter("b.xhtml", "<p>Beta.</p>", "Zweites Kapitel"));

        Assert.Equal("# Erstes Kapitel\n\nAlpha.\n\n# Zweites Kapitel\n\nBeta.", book.Text);
    }

    [Fact]
    public void Without_a_toc_entry_the_first_heading_is_the_title_and_is_not_repeated_in_the_body()
    {
        var book = Convert(new TestEpub { TocKind = "none" }
            .Chapter("a.xhtml", "<h2 class=\"chapter\">  Kapitel <em>1</em> </h2><p>Text.</p><h3>Subheading</h3><p>More.</p>"));

        Assert.Equal("# Kapitel 1\n\nText.\n\nSubheading\n\nMore.", book.Text);
    }

    [Fact]
    public void A_heading_that_repeats_the_toc_title_is_dropped_and_a_different_one_kept()
    {
        var book = Convert(new TestEpub()
            .Chapter("a.xhtml", "<h1>CHAPTER I</h1><p>Same title.</p>", "Chapter I")
            .Chapter("b.xhtml", "<h1>The Storm</h1><p>Other title.</p>", "Chapter II"));

        Assert.Equal("# Chapter I\n\nSame title.\n\n# Chapter II\n\nThe Storm\n\nOther title.", book.Text);
    }

    [Fact]
    public void Inline_markup_is_dropped_br_breaks_lines_and_html_whitespace_collapses()
    {
        var book = Convert(new TestEpub().Chapter(
            "a.xhtml",
            """
            <div class="poem">
              <p>Roses <b>are</b>
                 <span class="x">red</span>,<br/>violets&nbsp;are&#160;blue &mdash; <i>sugar</i>&hellip;</p>
            </div>
            <blockquote><p>Quoted.</p></blockquote>
            <ul><li>One</li><li>Two</li></ul>
            """,
            "Poem"));

        Assert.Equal("# Poem\n\nRoses are red,\nviolets are blue — sugar…\n\nQuoted.\n\nOne\n\nTwo", book.Text);
    }

    [Fact]
    public void Soft_hyphens_zero_width_characters_and_footnote_references_are_removed()
    {
        var book = Convert(new TestEpub().Chapter(
            "a.xhtml",
            "<p>Unab­hängig​keit<a epub:type=\"noteref\" href=\"n.xhtml#1\">1</a> ist wichtig.</p>",
            "Kapitel"));

        Assert.Equal("# Kapitel\n\nUnabhängigkeit ist wichtig.", book.Text);
    }

    [Fact]
    public void Chapters_without_text_non_linear_items_images_and_scripts_are_ignored()
    {
        var book = Convert(new TestEpub()
            .Chapter("cover.xhtml", "<div><img src=\"cover.jpg\" alt=\"Cover\"/></div>", "Cover")
            .Chapter("notes.xhtml", "<p>Footnote text.</p>", "Notes", linear: false)
            .Chapter("a.xhtml", "<script>var x = 1;</script><svg><text>vector</text></svg><p>Body.</p>", "Start"));

        Assert.Equal("# Start\n\nBody.", book.Text);
    }

    [Theory]
    [InlineData("nav")]
    [InlineData("ncx")]
    public void Fragment_entries_split_one_file_into_sections_at_the_targeted_elements(string tocKind)
    {
        // Like Project Gutenberg editions: one file, chapters marked by ids the table of contents points to.
        var book = Convert(new TestEpub { TocKind = tocKind }
            .Chapter("book.xhtml", """
                <p>Produced by volunteers.</p>
                <h1 id="t">DIE<br/>VERWANDLUNG</h1>
                <p>VON FRANZ KAFKA</p>
                <h2 id="c1"><a id="page5"></a>I.</h2>
                <p>Als Gregor erwachte.</p>
                <h2><a id="c2"></a>II.</h2>
                <p>Erst am Abend.</p>
                <div id="c3"><p>Ohne Überschrift.</p></div>
                """)
            .TocEntry("book.xhtml#t", "Die Verwandlung")
            .TocEntry("book.xhtml#c1", "I.")
            .TocEntry("book.xhtml#c2", "II.")
            .TocEntry("book.xhtml#c3", "III."));

        Assert.Equal(
            "Produced by volunteers.\n\n# Die Verwandlung\n\nVON FRANZ KAFKA\n\n# I.\n\nAls Gregor erwachte.\n\n# II.\n\nErst am Abend.\n\n# III.\n\nOhne Überschrift.",
            book.Text);
    }

    [Fact]
    public void A_heading_that_differs_from_the_fragment_title_is_kept_as_text()
    {
        var book = Convert(new TestEpub()
            .Chapter("book.xhtml", "<h2 id=\"c1\">Chapter One: The Storm</h2><p>Rain.</p>")
            .TocEntry("book.xhtml#c1", "1"));

        Assert.Equal("# 1\n\nChapter One: The Storm\n\nRain.", book.Text);
    }

    [Fact]
    public void A_title_without_text_before_the_next_title_is_dropped()
    {
        var book = Convert(new TestEpub()
            .Chapter("book.xhtml", "<h2 id=\"p1\">Part One</h2><h3 id=\"c1\">Chapter 1</h3><p>Text.</p>")
            .TocEntry("book.xhtml#p1", "Part One")
            .TocEntry("book.xhtml#c1", "Chapter 1"));

        Assert.Equal("# Chapter 1\n\nText.", book.Text);
    }

    [Fact]
    public void An_untitled_chapter_continues_the_previous_section_after_import()
    {
        var book = Convert(new TestEpub()
            .Chapter("a.xhtml", "<p>First part.</p>", "Part One")
            .Chapter("a2.xhtml", "<p>Continued in a second file.</p>"));

        var document = DocumentImporter.Import(Guid.NewGuid(), DocumentLanguage.En, book.Text, book.Title);

        var section = Assert.Single(document.Sections);
        Assert.Equal("Part One", section.Title);
        Assert.Equal(["First part.", "Continued in a second file."], section.Sentences.OrderBy(s => s.Order).Select(s => s.Text));
    }

    [Fact]
    public void Imported_book_has_one_section_per_chapter_and_keeps_every_character()
    {
        var book = Convert(new TestEpub()
            .Chapter("1.xhtml", "<p>Dr. Weber kam am 3. Mai. Er blieb lange.</p><p>„Komm!“, sagte er.</p>", "Kapitel 1")
            .Chapter("2.xhtml", "<p>Am Abend regnete es. Niemand ging hinaus.</p>", "Kapitel 2"));

        var document = DocumentImporter.Import(Guid.NewGuid(), DocumentLanguage.De, book.Text, book.Title);

        Assert.Equal(["Kapitel 1", "Kapitel 2"], document.Sections.OrderBy(s => s.Order).Select(s => s.Title));
        foreach (var section in document.Sections)
        {
            foreach (var paragraph in section.Sentences.GroupBy(s => s.ParagraphIndex))
            {
                var joined = string.Join(' ', paragraph.OrderBy(s => s.Order).Select(s => s.Text));
                Assert.Contains(joined, book.Text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Metadata_title_and_language_are_reported()
    {
        var book = Convert(new TestEpub { Title = "  Der   Sturm ", Language = "de-DE" }.Chapter("a.xhtml", "<p>Text.</p>", "Eins"));

        Assert.Equal("Der Sturm", book.Title);
        Assert.Equal("de", book.Language);
    }

    [Fact]
    public void Missing_metadata_is_null_and_a_long_title_is_cut_to_the_default_length()
    {
        Assert.Null(Convert(new TestEpub { Title = null, Language = null }.Chapter("a.xhtml", "<p>T.</p>", "x")).Title);

        var longTitle = string.Join(' ', Enumerable.Repeat("Word", 60));
        var book = Convert(new TestEpub { Title = longTitle }.Chapter("a.xhtml", "<p>T.</p>", "x"));

        Assert.True(book.Title!.Length <= DocumentLimits.DefaultTitleLength);
        Assert.StartsWith("Word Word", book.Title);
    }

    [Fact]
    public void Hrefs_are_resolved_relative_to_the_package_and_percent_decoded()
    {
        var book = Convert(new TestEpub { PackageDirectory = "content/" }
            .Chapter("text/chapter%201.xhtml", "<p>Spaces in names.</p>", "Eins"));

        Assert.Equal("# Eins\n\nSpaces in names.", book.Text);
    }

    [Theory]
    [InlineData("OEBPS/", "../x.xhtml", "x.xhtml")]
    [InlineData("OEBPS/text/", "./a%20b.xhtml", "OEBPS/text/a b.xhtml")]
    [InlineData("", "META-INF/../OEBPS/c.xhtml", "OEBPS/c.xhtml")]
    public void Resolve_applies_dot_segments(string directory, string href, string expected) =>
        Assert.Equal(expected, EpubConverter.Resolve(directory, href));

    [Fact]
    public void A_file_that_is_not_a_zip_is_rejected() =>
        Assert.Throws<EpubFormatException>(() => Convert(Encoding.UTF8.GetBytes("plain text, not a book")));

    [Fact]
    public void A_zip_without_container_xml_is_rejected()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("hello.txt");
        }

        Assert.Throws<EpubFormatException>(() => Convert(buffer.ToArray()));
    }

    [Fact]
    public void A_book_without_text_documents_in_the_spine_is_rejected() =>
        Assert.Throws<EpubFormatException>(() => Convert(new TestEpub()));

    [Fact]
    public void A_book_with_encrypted_content_documents_is_rejected()
    {
        var epub = new TestEpub().Chapter("a.xhtml", "<p>Secret.</p>", "One").File("META-INF/encryption.xml", """
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData><enc:CipherData><enc:CipherReference URI="OEBPS/a.xhtml"/></enc:CipherData></enc:EncryptedData>
            </encryption>
            """);

        var error = Assert.Throws<EpubFormatException>(() => Convert(epub));
        Assert.Contains("DRM", error.Message);
    }

    [Fact]
    public void Obfuscated_fonts_alone_do_not_reject_the_book()
    {
        var epub = new TestEpub().Chapter("a.xhtml", "<p>Readable.</p>", "One").File("META-INF/encryption.xml", """
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData><enc:CipherData><enc:CipherReference URI="OEBPS/fonts/serif.otf"/></enc:CipherData></enc:EncryptedData>
            </encryption>
            """);

        Assert.Equal("# One\n\nReadable.", Convert(epub).Text);
    }

    [Fact]
    public void A_package_document_with_a_dtd_entity_is_rejected_without_resolving_it()
    {
        var epub = new TestEpub().Chapter("a.xhtml", "<p>x</p>", "One");
        var bytes = epub.Build();
        using var buffer = new MemoryStream();
        buffer.Write(bytes);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("META-INF/container.xml")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("META-INF/container.xml").Open());
            writer.Write("""
                <?xml version="1.0"?>
                <!DOCTYPE c [ <!ENTITY xxe SYSTEM "file:///etc/passwd"> ]>
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles>
                <rootfile full-path="&xxe;" media-type="application/oebps-package+xml"/></rootfiles></container>
                """);
        }

        Assert.Throws<EpubFormatException>(() => Convert(buffer.ToArray()));
    }

    [Fact]
    public void An_entry_that_inflates_beyond_the_limit_is_rejected()
    {
        var huge = "<p>" + new string(' ', (int)EpubConverter.MaxEntryBytes) + "</p>";

        Assert.Throws<EpubFormatException>(() => Convert(new TestEpub().Chapter("a.xhtml", huge, "Big")));
    }
}
