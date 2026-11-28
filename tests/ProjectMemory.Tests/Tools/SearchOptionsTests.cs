namespace ProjectMemory.Tests.Tools;

using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Routing;
using ProjectMemory.Search;
using ProjectMemory.Tools;

/// <summary>
/// Verifies the typed search options and project lifecycle status against the established MCP contract.
/// </summary>
[TestClass]
public sealed class SearchOptionsTests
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
    /// Verifies that all search and project status enum members retain their explicit string wire values.
    /// </summary>
    [TestMethod]
    public void EnumsPreserveWireNames()
    {
        AssertWireNames<SearchSyntax>([(SearchSyntax.Literal, "literal"), (SearchSyntax.Regex, "regex")]);
        AssertWireNames<SearchEngine>([(SearchEngine.Default, "default"), (SearchEngine.Pcre2, "pcre2")]);
        AssertWireNames<SearchCase>([(SearchCase.Ignore, "ignore"), (SearchCase.Sensitive, "sensitive"), (SearchCase.Smart, "smart")]);
        AssertWireNames<SearchBoundary>([(SearchBoundary.Any, "any"), (SearchBoundary.Word, "word"), (SearchBoundary.Line, "line")]);
        AssertWireNames<SearchView>([(SearchView.Lines, "lines"), (SearchView.Files, "files"), (SearchView.Counts, "counts")]);
        AssertWireNames<ProjectStatus>([(ProjectStatus.Active, "active"), (ProjectStatus.Archived, "archived")]);
    }

    /// <summary>
    /// Verifies that omitted search options retain their previous defaults when constructed or bound from JSON.
    /// </summary>
    [TestMethod]
    public void OmittedSearchOptionsPreserveDefaults()
    {
        var options = AdministrationTools.SerializerOptions;
        var match = JsonSerializer.Deserialize<SearchMatch>("{}", options)!;
        var output = JsonSerializer.Deserialize<SearchOutput>("{}", options)!;
        Assert.AreEqual(new SearchMatch(), match);
        Assert.AreEqual(new SearchOutput(), output);
        Assert.AreEqual(SearchSyntax.Literal, match.Syntax);
        Assert.AreEqual(SearchEngine.Default, match.Engine);
        Assert.AreEqual(SearchCase.Ignore, match.Case);
        Assert.AreEqual(SearchBoundary.Any, match.Boundary);
        Assert.AreEqual(SearchView.Lines, output.View);
        var matchJson = JsonSerializer.SerializeToElement(match, options);
        var outputJson = JsonSerializer.SerializeToElement(output, options);
        Assert.AreEqual("literal", matchJson.GetProperty("syntax").GetString());
        Assert.AreEqual("default", matchJson.GetProperty("engine").GetString());
        Assert.AreEqual("ignore", matchJson.GetProperty("case").GetString());
        Assert.AreEqual("any", matchJson.GetProperty("boundary").GetString());
        Assert.AreEqual("lines", outputJson.GetProperty("view").GetString());
    }

    /// <summary>
    /// Verifies that undefined enum values and incompatible typed options cannot pass search request validation.
    /// </summary>
    [TestMethod]
    public void InvalidTypedOptionsAreRejected()
    {
        var request = new SearchRequest("needle", "", null, new(), new(), new());
        request.Validate();
        foreach (var invalid in new[]
        {
            request with { Match = new(Syntax: (SearchSyntax)int.MaxValue) },
            request with { Match = new(Engine: (SearchEngine)int.MaxValue) },
            request with { Match = new(Case: (SearchCase)int.MaxValue) },
            request with { Match = new(Boundary: (SearchBoundary)int.MaxValue) },
            request with { Output = new(View: (SearchView)int.MaxValue) },
            request with { Match = new(Engine: SearchEngine.Pcre2) },
            request with { Match = new(Multiline: true) },
            request with { Match = new(Syntax: SearchSyntax.Regex, Invert: true, Multiline: true) },
            request with { Output = new(View: SearchView.Files, Before: 1) },
            request with { Output = new(View: SearchView.Counts, After: 1) }
        })
        {
            Assert.AreEqual(ErrorCode.InvalidArgument, Assert.ThrowsExactly<MemoryFileException>(invalid.Validate).Code);
        }
    }

    #endregion

    #region Private Methods

    private static void AssertWireNames<TEnum>((TEnum Value, string Name)[] expected) where TEnum : struct, Enum
    {
        CollectionAssert.AreEquivalent(Enum.GetValues<TEnum>(), expected.Select(item => item.Value).ToArray());
        var options = AdministrationTools.SerializerOptions;
        foreach (var item in expected)
        {
            var member = typeof(TEnum).GetField(item.Value.ToString())!;
            Assert.AreEqual(item.Name, member.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name);
            var json = JsonSerializer.SerializeToElement(item.Value, options);
            Assert.AreEqual(item.Name, json.GetString());
            Assert.AreEqual(item.Value, JsonSerializer.Deserialize<TEnum>(json, options));
        }

        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<TEnum>("0", options));
    }

    #endregion

    #region Test Classes

    #endregion
}
