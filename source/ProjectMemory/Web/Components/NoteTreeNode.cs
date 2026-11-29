namespace ProjectMemory.Web.Components;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Represents a folder or exact Markdown path in the browser's navigation tree.
/// </summary>
/// <param name="Name">The display name of this node.</param>
/// <param name="Path">The exact note path, or null for a folder.</param>
/// <param name="Children">Child nodes for a folder.</param>
public sealed record NoteTreeNode(string Name, string? Path, IReadOnlyList<NoteTreeNode> Children)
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

    /// <summary>
    /// Builds a tree from the exact bounded project-relative paths.
    /// </summary>
    /// <param name="paths">All visible note paths in the selected project.</param>
    /// <param name="filter">Optional case-insensitive substring of the relative path.</param>
    /// <returns>The matching root-level nodes, folders first, including their parent folders.</returns>
    internal static IReadOnlyList<NoteTreeNode> Build(IEnumerable<string> paths, string? filter = null)
    {
        return BuildLevel(string.IsNullOrEmpty(filter) ? paths : paths.Where(path => path.Contains(filter, StringComparison.OrdinalIgnoreCase)), string.Empty);
    }

    #endregion

    #region Private Methods

    private static IReadOnlyList<NoteTreeNode> BuildLevel(IEnumerable<string> paths, string prefix)
    {
        var nodes = new List<NoteTreeNode>();
        foreach (var group in paths.GroupBy(path => path.Split('/', 2)[0], StringComparer.Ordinal))
        {
            // An exact file and a directory cannot occupy the same path in the store.
            var rest = group.Where(path => path.Contains('/')).Select(path => path[(group.Key.Length + 1)..]).ToArray();
            if (rest.Length == 0)
            {
                nodes.Add(new NoteTreeNode(group.Key, prefix + group.Key, []));
            }
            else
            {
                nodes.Add(new NoteTreeNode(group.Key, null, BuildLevel(rest, prefix + group.Key + "/")));
            }
        }

        return nodes.OrderBy(node => node.Path is not null).ThenBy(node => node.Name, StringComparer.Ordinal).ToArray();
    }

    #endregion
}
