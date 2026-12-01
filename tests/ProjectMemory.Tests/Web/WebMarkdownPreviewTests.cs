namespace ProjectMemory.Tests.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Web.Services;
using System;

/// <summary>
/// Verifies that previews of untrusted drafts remain passive while rendering Markdown formatting.
/// </summary>
[TestClass]
public sealed class WebMarkdownPreviewTests
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that headings, emphasis, code, tables and Unicode render without changing the input.
    /// </summary>
    [TestMethod]
    public void MarkdownFormattingIsRendered()
    {
        const string markdown = "# Heading\n\n**Bold** and *emphasis* — Grüße\n\n```csharp\nvar x = 1 < 2;\n```\n\n| A | B |\n| --- | --- |\n| 1 | 2 |\n";
        var html = WebMarkdownPreview.Render(markdown);
        StringAssert.Contains(html, "<h1>Heading</h1>");
        StringAssert.Contains(html, "<strong>Bold</strong>");
        StringAssert.Contains(html, "<em>emphasis</em>");
        StringAssert.Contains(html, "Grüße");
        StringAssert.Contains(html, "&lt; 2;");
        StringAssert.Contains(html, "<table>");
        Assert.AreEqual(string.Empty, WebMarkdownPreview.Render(string.Empty));
    }

    /// <summary>
    /// Verifies that raw HTML, scripts and external-resource elements are escaped rather than executed.
    /// </summary>
    [TestMethod]
    public void EmbeddedHtmlIsEscaped()
    {
        const string markdown = "<script>alert(1)</script>\n\n<img src=https://example.invalid/a onerror=alert(1)>\n\n<iframe src=/logout></iframe>\n\n<svg><foreignObject>unsafe</foreignObject></svg>\n\nInline <b>text</b>.";
        var html = WebMarkdownPreview.Render(markdown);
        foreach (var tag in new[] { "<script", "<img", "<iframe", "<svg", "<foreignObject", "<b>" })
        {
            Assert.IsFalse(html.Contains(tag, StringComparison.OrdinalIgnoreCase), tag);
        }

        StringAssert.Contains(html, "&lt;script&gt;");
        StringAssert.Contains(html, "&lt;img");
    }

    /// <summary>
    /// Verifies that link, reference, image and autolink labels remain visible without navigation or resource loading.
    /// </summary>
    [TestMethod]
    public void LinksAndImagesArePassive()
    {
        const string markdown = "[external](https://example.invalid/) [local](/logout) [unsafe](javascript:alert%281%29) ![remote image](https://example.invalid/image.png) ![local image](/private.png)\n\n[reference][ref] ![reference image][image]\n\n<https://example.invalid/> <user@example.invalid>\n\n[ref]: https://example.invalid/reference\n[image]: https://example.invalid/image\n";
        var html = WebMarkdownPreview.Render(markdown);
        foreach (var label in new[] { "external", "local", "unsafe", "remote image", "local image", "reference", "reference image", "https://example.invalid/", "user@example.invalid" })
        {
            StringAssert.Contains(html, label);
        }

        foreach (var attribute in new[] { "<a ", "<img", "href=", "src=" })
        {
            Assert.IsFalse(html.Contains(attribute, StringComparison.OrdinalIgnoreCase), attribute);
        }
    }

    /// <summary>
    /// Verifies that encoded markup and quote characters cannot introduce new HTML elements or attributes.
    /// </summary>
    [TestMethod]
    public void EncodedMarkupRemainsText()
    {
        var html = WebMarkdownPreview.Render("&lt;script&gt;alert(1)&lt;/script&gt;\n\n[&lt;img src=x&gt;](https://example.invalid \"unsafe title\")\n\n```html\n<img src=x onerror=alert(1)>\n```");
        Assert.IsFalse(html.Contains("<script", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("<img", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("href=", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "&lt;img");
    }

    /// <summary>
    /// Verifies that supported Markdown and raw HTML images load only with an explicit opt-in.
    /// </summary>
    [TestMethod]
    public void HttpsImagesRequireOptIn()
    {
        const string markdown = "![Diagram](https://example.invalid/diagram.png \"Diagram title\")\n\n<img src=\"https://example.invalid/user-attachments/assets/sample-image\" width=\"750\" height=\"400\" alt=\"Screenshot\" />\n\nInline <IMG SRC='https://example.invalid/inline.png' alt='Inline'> text.\n\n![Reference][image]\n\n[image]: https://example.invalid/reference.png";
        var disabled = WebMarkdownPreview.Render(markdown);
        Assert.IsFalse(disabled.Contains("<img", StringComparison.OrdinalIgnoreCase));
        var enabled = WebMarkdownPreview.Render(markdown, true);
        StringAssert.Contains(enabled, "src=\"https://example.invalid/diagram.png\"");
        StringAssert.Contains(enabled, "alt=\"Diagram\"");
        StringAssert.Contains(enabled, "title=\"Diagram title\"");
        StringAssert.Contains(enabled, "src=\"https://example.invalid/user-attachments/assets/sample-image\"");
        StringAssert.Contains(enabled, "width=\"750\"");
        StringAssert.Contains(enabled, "height=\"400\"");
        StringAssert.Contains(enabled, "src=\"https://example.invalid/inline.png\"");
        StringAssert.Contains(enabled, "src=\"https://example.invalid/reference.png\"");
        StringAssert.Contains(enabled, "referrerpolicy=\"no-referrer\"");
    }

    /// <summary>
    /// Verifies that opt-in cannot activate unsupported URLs, attributes, raw HTML or images inside code blocks.
    /// </summary>
    /// <param name="markdown">Untrusted input that must not produce an image.</param>
    [TestMethod]
    [DataRow("![HTTP](http://example.invalid/image.png)")]
    [DataRow("![relative](/logout)")]
    [DataRow("![scheme relative](//example.invalid/image.png)")]
    [DataRow("![data](data:image/png;base64,AAAA)")]
    [DataRow("![javascript](javascript:alert%281%29)")]
    [DataRow("<img src=\"https://user:password@example.invalid/a\" />")]
    [DataRow("<img src=\"https://example.invalid/a\" onerror=\"alert(1)\" />")]
    [DataRow("<img src=\"https://example.invalid/a\" srcset=\"https://example.invalid/b\" />")]
    [DataRow("<img src=\"https://example.invalid/a\" src=\"https://example.invalid/b\" />")]
    [DataRow("<img src=\"https://example.invalid/a\" width=\"100%\" />")]
    [DataRow("<img src=\"jav&#x61;script:alert(1)\" />")]
    [DataRow("<script><img src=\"https://example.invalid/a\" /></script>")]
    [DataRow("<iframe src=\"https://example.invalid/a\"></iframe>")]
    [DataRow("```html\n<img src=\"https://example.invalid/a\" />\n```")]
    [DataRow("`<img src=\"https://example.invalid/a\" />`")]
    public void UnsupportedImagesRemainPassive(string markdown)
    {
        var html = WebMarkdownPreview.Render(markdown, true);
        foreach (var tag in new[] { "<img", "<script", "<iframe", "<a " })
        {
            Assert.IsFalse(html.Contains(tag, StringComparison.OrdinalIgnoreCase), tag);
        }
    }

    /// <summary>
    /// Verifies that decoded attribute values are re-encoded instead of introducing additional attributes or elements.
    /// </summary>
    [TestMethod]
    public void ImageAttributesCannotInjectMarkup()
    {
        const string markdown = "<img src=\"https://example.invalid/a?x=1&amp;y=2\" alt=\"&quot; onerror=&quot;alert(1) &lt;script&gt;\" />";
        var html = WebMarkdownPreview.Render(markdown, true);
        StringAssert.Contains(html, "src=\"https://example.invalid/a?x=1&amp;y=2\"");
        StringAssert.Contains(html, "alt=\"&quot; onerror=&quot;alert(1) &lt;script&gt;\"");
        Assert.IsFalse(html.Contains(" onerror=\"", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains("<script", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Verifies that rendered blocks carry their one-based source line without accepting user-supplied anchors.
    /// </summary>
    [TestMethod]
    public void BlocksHaveSourceLineAnchors()
    {
        var html = WebMarkdownPreview.Render("# Heading\n\nParagraph\n\n```text\ncontent\n```\n\n<div data-source-line=999>unsafe</div>", true);
        StringAssert.Contains(html, "data-source-line=\"1\"");
        StringAssert.Contains(html, "data-source-line=\"3\"");
        StringAssert.Contains(html, "data-source-line=\"5\"");
        StringAssert.Contains(html, "&lt;div data-source-line=999&gt;");
        Assert.IsFalse(html.Contains("<div data-source-line=999>", StringComparison.Ordinal));
    }

    #endregion

    #region Private Methods

    #endregion

    #region Test Classes

    #endregion
}
