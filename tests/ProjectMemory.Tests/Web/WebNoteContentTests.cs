namespace ProjectMemory.Tests.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Tools;
using ProjectMemory.Web.Services;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using System;

/// <summary>Verifies lossless unchanged edits and the bounded browser transfer contract.</summary>
[TestClass]
public sealed class WebNoteContentTests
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
    /// Verifies that merely opening and saving mixed line endings does not change the raw text.
    /// </summary>
    [TestMethod]
    public void UnchangedTextRetainsMixedEndingsAndBom()
    {
        const string original = "\uFEFFa\r\nb\rc\n\U0001F642";
        Assert.AreEqual("a\nb\nc\n\U0001F642", WebNoteContent.ForEditor(original));
        Assert.AreEqual(original, WebNoteContent.PrepareSave(original, WebNoteContent.ForEditor(original)));
    }

    /// <summary>
    /// Verifies that a changed note uses LF without removing its existing BOM or final newline.
    /// </summary>
    [TestMethod]
    public void ChangedTextUsesLfAndPreservesBom()
    {
        Assert.AreEqual("\uFEFFupdated\nnext\n", WebNoteContent.PrepareSave("\uFEFFold\r\n", "updated\r\nnext\r"));
        Assert.AreEqual("updated", WebNoteContent.PrepareSave("old\r\n", "updated"));
        Assert.AreEqual("", WebNoteContent.PrepareSave("old\n", ""));
    }

    /// <summary>
    /// Verifies that empty, Unicode and maximum-size editor snapshots can be received in full.
    /// </summary>
    [TestMethod]
    public async Task CompleteTransferSupportsEmptyUnicodeAndMaximumSize()
    {
        foreach (var text in new[] { "", "\uFEFF\U0001F642\n", new string('x', MemoryFileStore.MaximumBytes) })
        {
            var bytes = WebNoteContent.CreateTransfer(text);
            using var stream = new MemoryStream(bytes);
            Assert.AreEqual(text, await WebNoteContent.ReadTransferAsync(stream, bytes.Length, CancellationToken.None));
        }
    }

    /// <summary>
    /// Verifies that truncated, oversized, malformed and invalid UTF-8 streams are refused.
    /// </summary>
    [TestMethod]
    public async Task InvalidTransferCannotBeAccepted()
    {
        await RejectAsync([1, 65], 3, ErrorCode.InvalidContent);
        await RejectAsync([1, 65], 1, ErrorCode.InvalidContent);
        await RejectAsync([2], 1, ErrorCode.InvalidContent);
        await RejectAsync([1, 0], 2, ErrorCode.InvalidContent);
        await RejectAsync([1, 0xC0, 0xAF], 3, ErrorCode.InvalidEncoding);
        await RejectAsync([1], MemoryFileStore.MaximumBytes + 2L, ErrorCode.ContentTooLarge);
    }

    /// <summary>
    /// Verifies that cancellation prevents completion of an incoming stream.
    /// </summary>
    [TestMethod]
    public async Task CancellationRefusesTransfer()
    {
        using var stream = new MemoryStream([1, 65]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => WebNoteContent.ReadTransferAsync(stream, 2, cancellation.Token));
    }

    #endregion

    #region Private Methods

    private static async Task RejectAsync(byte[] bytes, long declaredLength, ErrorCode code)
    {
        using var stream = new MemoryStream(bytes);
        var error = await Assert.ThrowsAsync<MemoryFileException>(() => WebNoteContent.ReadTransferAsync(stream, declaredLength, CancellationToken.None));
        Assert.AreEqual(code, error.Code);
    }

    #endregion

    #region Test Classes

    #endregion
}
