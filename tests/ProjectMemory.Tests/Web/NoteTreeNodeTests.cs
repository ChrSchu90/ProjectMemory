namespace ProjectMemory.Tests.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Web.Components;
using System.Linq;

/// <summary>
/// Verifies the path filter used by the web note tree.
/// </summary>
[TestClass]
public sealed class NoteTreeNodeTests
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
    /// Verifies that the filter matches paths without changing case and retains only the matching notes and their ancestors.
    /// </summary>
    [TestMethod]
    public void PathFilterRetainsMatchingAncestorsAndExactCasing()
    {
        string[] paths = ["Architecture/Backend/Overview.md", "Architecture/Frontend.md", "Other/Overview.md", "README.md"];
        var tree = NoteTreeNode.Build(paths, "backend/OVER");
        Assert.HasCount(1, tree);
        Assert.AreEqual("Architecture", tree[0].Name);
        Assert.IsNull(tree[0].Path);
        var folder = tree[0].Children.Single();
        Assert.AreEqual("Backend", folder.Name);
        var note = folder.Children.Single();
        Assert.AreEqual("Overview.md", note.Name);
        Assert.AreEqual(paths[0], note.Path);
        var byFolder = NoteTreeNode.Build(paths, "architecture/");
        Assert.HasCount(1, byFolder);
        Assert.HasCount(2, byFolder[0].Children);
        Assert.HasCount(2, NoteTreeNode.Build(paths, "overview.md"));
        Assert.HasCount(0, NoteTreeNode.Build(paths, "unmatched"));
        var restored = NoteTreeNode.Build(paths, string.Empty);
        Assert.HasCount(3, restored);
        Assert.AreEqual("README.md", restored[2].Path);
    }

    #endregion

    #region Private Methods

    #endregion

    #region Test Classes

    #endregion
}
