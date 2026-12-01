namespace ProjectMemory.Web.Authentication;

using Microsoft.AspNetCore.DataProtection.Repositories;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Xml.Linq;

/// <summary>
/// Keeps the framework-managed XML key ring in memory for the lifetime of the host.
/// </summary>
internal sealed class InMemoryXmlRepository : IXmlRepository
{
    #region Static Fields

    #endregion

    #region Private Fields

    private readonly Lock _sync = new();
    private readonly List<XElement> _elements = [];

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Returns an independent snapshot of all stored key and revocation elements.
    /// </summary>
    /// <returns>Read-only collection of detached XML element copies.</returns>
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (_sync)
        {
            return _elements.Select(element => new XElement(element)).ToList().AsReadOnly();
        }
    }

    /// <summary>
    /// Stores an independent copy of a framework-managed XML element without writing it to disk.
    /// </summary>
    /// <param name="element">The key or revocation element to store.</param>
    /// <param name="friendlyName">The framework's suggested storage name, not needed by this repository.</param>
    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        var copy = new XElement(element);
        lock (_sync)
        {
            _elements.Add(copy);
        }
    }

    #endregion

    #region Private Methods

    #endregion
}
