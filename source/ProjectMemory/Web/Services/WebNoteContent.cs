namespace ProjectMemory.Web.Services;

using ProjectMemory.MemoryFiles;
using ProjectMemory.Tools;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;

/// <summary>
/// Owns the web-only LF editing policy and bounded, strict UTF-8 stream decoding.
/// </summary>
internal static class WebNoteContent
{
    #region Static Fields

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const byte FrameVersion = 1;

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Returns browser text, stripping only the initial BOM and normalizing line endings.
    /// </summary>
    /// <param name="content">The complete, original decoded note.</param>
    /// <returns>The editor text without the file's BOM.</returns>
    internal static string ForEditor(string content)
    {
        return Normalize(content.StartsWith('\uFEFF') ? content[1..] : content);
    }

    /// <summary>
    /// Frames UTF-8 editor text for a complete, nonempty browser transfer even for an empty note.
    /// </summary>
    /// <param name="content">The editor's normalized text.</param>
    /// <returns>The one-byte version marker and encoded text without adding a BOM.</returns>
    internal static byte[] CreateTransfer(string content)
    {
        var length = Utf8.GetByteCount(content);
        if (length > MemoryFileStore.MaximumBytes)
            throw new MemoryFileException(ErrorCode.ContentTooLarge);
        var framed = new byte[length + 1];
        framed[0] = FrameVersion;
        Utf8.GetBytes(content.AsSpan(), framed.AsSpan(1));
        return framed;
    }

    /// <summary>
    /// Produces the approved replacement, preserving the original bytes when the visible text is unchanged.
    /// </summary>
    /// <param name="original">Complete original content, including any BOM.</param>
    /// <param name="edited">The complete received editor content.</param>
    /// <returns>The original or normalized replacement text, retaining an original BOM.</returns>
    internal static string PrepareSave(string original, string edited)
    {
        var normalized = Normalize(edited);
        if (string.Equals(ForEditor(original), normalized, StringComparison.Ordinal))
            return original;
        return original.StartsWith('\uFEFF') ? "\uFEFF" + normalized : normalized;
    }

    /// <summary>
    /// Decodes a complete version-prefixed browser stream, including an empty note, before acquiring any project lock.
    /// </summary>
    /// <param name="stream">The browser-owned framed UTF-8 stream.</param>
    /// <param name="length">The expected number of bytes including its one-byte frame.</param>
    /// <param name="token">Cancellation while transferring.</param>
    /// <returns>The complete editor text.</returns>
    internal static async Task<string> ReadTransferAsync(Stream stream, long length, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (length < 1 || length > MemoryFileStore.MaximumBytes + 1L)
            throw new MemoryFileException(length > MemoryFileStore.MaximumBytes + 1L ? ErrorCode.ContentTooLarge : ErrorCode.InvalidArgument);
        var bytes = new byte[(int)length];
        try
        {
            await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        }
        catch (EndOfStreamException)
        {
            throw new MemoryFileException(ErrorCode.InvalidContent);
        }

        var trailing = new byte[1];
        if (bytes[0] != FrameVersion || await stream.ReadAsync(trailing, token).ConfigureAwait(false) != 0 || bytes.AsSpan(1).Contains((byte)0))
            throw new MemoryFileException(ErrorCode.InvalidContent);
        try
        {
            token.ThrowIfCancellationRequested();
            return Utf8.GetString(bytes, 1, bytes.Length - 1);
        }
        catch (DecoderFallbackException)
        {
            throw new MemoryFileException(ErrorCode.InvalidEncoding);
        }
    }

    #endregion

    #region Private Methods

    private static string Normalize(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    #endregion
}
