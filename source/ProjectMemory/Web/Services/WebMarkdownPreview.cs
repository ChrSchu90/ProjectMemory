namespace ProjectMemory.Web.Services;

using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

/// <summary>
/// Renders untrusted Markdown with source-line anchors and explicitly permitted HTTPS images.
/// </summary>
internal static class WebMarkdownPreview
{
    #region Static Fields

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().UsePreciseSourceLocation().Build();
    private static readonly Regex ImageAttribute = new("""\G\s+([a-zA-Z][a-zA-Z0-9:_-]*)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+))""", RegexOptions.CultureInvariant);

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Renders a complete, already bounded editor snapshot as passive HTML.
    /// </summary>
    /// <param name="markdown">The current draft, which may contain untrusted content.</param>
    /// <param name="loadExternalImages">Whether the browser may load explicitly supported HTTPS images.</param>
    /// <returns>Rendered Markdown with escaped unsupported HTML, passive links and source-line anchors.</returns>
    internal static string Render(string markdown, bool loadExternalImages = false)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        // Raw HTML is parsed only to identify image tags in their Markdown context. It is never emitted verbatim.
        renderer.ObjectRenderers.Insert(0, new PassiveLinkRenderer(loadExternalImages));
        renderer.ObjectRenderers.Insert(0, new PassiveAutolinkRenderer());
        renderer.ObjectRenderers.Insert(0, new SafeHtmlInlineRenderer(loadExternalImages));
        renderer.ObjectRenderers.Insert(0, new SafeHtmlBlockRenderer(loadExternalImages));
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var block in document)
        {
            // Each top-level rendered block has a one-based source anchor. The browser interpolates between anchors.
            renderer.Write("<div data-source-line=\"");
            renderer.Write((block.Line + 1).ToString(CultureInfo.InvariantCulture));
            renderer.WriteLine("\">");
            renderer.Write(block);
            renderer.WriteLine("</div>");
        }

        writer.Flush();
        return writer.ToString();
    }

    #endregion

    #region Private Methods

    private static bool TryWriteHtmlImage(HtmlRenderer renderer, string raw)
    {
        // Recognize one complete image element, not fragments of arbitrary HTML. Reject unknown or duplicate attributes.
        var tag = raw.Trim();
        if (tag.Length > 8192 || !tag.StartsWith("<img", StringComparison.OrdinalIgnoreCase))
            return false;
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var position = 4;
        while (true)
        {
            var match = ImageAttribute.Match(tag, position);
            if (!match.Success)
                break;
            var name = match.Groups[1].Value.ToLowerInvariant();
            if (name is not ("src" or "alt" or "title" or "width" or "height"))
                return false;
            var value = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Value;
            if (!attributes.TryAdd(name, WebUtility.HtmlDecode(value)))
                return false;
            position += match.Length;
        }

        if (tag[position..].Trim() is not (">" or "/>"))
            return false;
        return TryWriteImage(renderer, attributes.GetValueOrDefault("src"), attributes.GetValueOrDefault("alt") ?? string.Empty,
            attributes.GetValueOrDefault("title"), attributes.GetValueOrDefault("width"), attributes.GetValueOrDefault("height"));
    }

    private static bool TryWriteImage(HtmlRenderer renderer, string? source, string alt, string? title, string? width = null, string? height = null)
    {
        if (source is null || !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var character in source)
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character) || character == '\\')
                return false;
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            return false;
        if (!ValidDimension(width) || !ValidDimension(height))
            return false;
        renderer.Write("<img referrerpolicy=\"no-referrer\" loading=\"lazy\" decoding=\"async\"");
        WriteImageAttribute(renderer, "src", uri.AbsoluteUri);
        WriteImageAttribute(renderer, "alt", alt);
        WriteImageAttribute(renderer, "title", title);
        WriteImageAttribute(renderer, "width", width);
        WriteImageAttribute(renderer, "height", height);
        renderer.Write(" />");
        return true;
    }

    private static bool ValidDimension(string? dimension)
    {
        return dimension is null || int.TryParse(dimension, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is > 0 and <= 4096;
    }

    private static void WriteImageAttribute(HtmlRenderer renderer, string name, string? value)
    {
        if (value is null)
            return;
        renderer.Write(" ");
        renderer.Write(name);
        renderer.Write("=\"");
        renderer.Write(HtmlEncoder.Default.Encode(value));
        renderer.Write("\"");
    }

    private static void AppendPlainText(ContainerInline container, StringBuilder text)
    {
        for (var child = container.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child)
            {
                case LiteralInline literal:
                    text.Append(literal.Content.ToString());
                    break;
                case CodeInline code:
                    text.Append(code.Content);
                    break;
                case HtmlEntityInline entity:
                    text.Append(entity.Transcoded.ToString());
                    break;
                case LineBreakInline:
                    text.Append(' ');
                    break;
                case ContainerInline nested:
                    AppendPlainText(nested, text);
                    break;
            }
        }
    }

    #endregion

    #region Renderers

    private sealed class PassiveLinkRenderer(bool loadExternalImages) : HtmlObjectRenderer<LinkInline>
    {
        #region Static Fields

        #endregion

        #region Private Fields

        #endregion

        #region Constructors

        #endregion

        #region Properties

        #endregion

        #region Public Methods

        /// <inheritdoc />
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            if (link.IsImage)
            {
                var alt = new StringBuilder();
                AppendPlainText(link, alt);
                if (loadExternalImages && TryWriteImage(renderer, link.GetDynamicUrl?.Invoke() ?? link.Url, alt.ToString(), link.Title))
                    return;
                renderer.WriteEscape(alt.ToString());
                return;
            }

            renderer.WriteChildren(link);
        }

        #endregion

        #region Private Methods

        #endregion
    }

    private sealed class PassiveAutolinkRenderer : HtmlObjectRenderer<AutolinkInline>
    {
        #region Static Fields

        #endregion

        #region Private Fields

        #endregion

        #region Constructors

        #endregion

        #region Properties

        #endregion

        #region Public Methods

        /// <inheritdoc />
        protected override void Write(HtmlRenderer renderer, AutolinkInline link)
        {
            renderer.WriteEscape(link.Url);
        }

        #endregion

        #region Private Methods

        #endregion
    }

    private sealed class SafeHtmlInlineRenderer(bool loadExternalImages) : HtmlObjectRenderer<HtmlInline>
    {
        #region Static Fields

        #endregion

        #region Private Fields

        #endregion

        #region Constructors

        #endregion

        #region Properties

        #endregion

        #region Public Methods

        /// <inheritdoc />
        protected override void Write(HtmlRenderer renderer, HtmlInline inline)
        {
            if (!loadExternalImages || !TryWriteHtmlImage(renderer, inline.Tag))
            {
                renderer.WriteEscape(inline.Tag);
            }
        }

        #endregion

        #region Private Methods

        #endregion
    }

    private sealed class SafeHtmlBlockRenderer(bool loadExternalImages) : HtmlObjectRenderer<HtmlBlock>
    {
        #region Static Fields

        #endregion

        #region Private Fields

        #endregion

        #region Constructors

        #endregion

        #region Properties

        #endregion

        #region Public Methods

        /// <inheritdoc />
        protected override void Write(HtmlRenderer renderer, HtmlBlock block)
        {
            var raw = block.Lines.ToString();
            if (!loadExternalImages || !TryWriteHtmlImage(renderer, raw))
            {
                renderer.Write("<pre>");
                renderer.WriteEscape(raw);
                renderer.WriteLine("</pre>");
            }
        }

        #endregion

        #region Private Methods

        #endregion
    }

    #endregion
}
