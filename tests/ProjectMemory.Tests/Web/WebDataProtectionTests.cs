namespace ProjectMemory.Tests.Web;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Web;
using ProjectMemory.Web.Authentication;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Xml.Linq;

/// <summary>
/// Verifies process-local data protection and safe access to the framework's XML key ring.
/// </summary>
[TestClass]
public sealed class WebDataProtectionTests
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
    /// Verifies that changes to input elements and returned snapshots cannot modify stored XML.
    /// </summary>
    [TestMethod]
    public void RepositoryStoresIndependentXmlSnapshots()
    {
        var repository = new InMemoryXmlRepository();
        var original = XElement.Parse("<key id='sample'><descriptor>original</descriptor></key>");
        var expected = new XElement(original);
        Assert.AreEqual(0, repository.GetAllElements().Count);
        repository.StoreElement(original, "key-sample");
        original.Element("descriptor")!.Value = "changed input";
        var snapshot = repository.GetAllElements();
        Assert.IsTrue(XNode.DeepEquals(expected, snapshot.Single()));
        snapshot.Single().Element("descriptor")!.Value = "changed output";
        repository.StoreElement(new XElement("revocation"), "revocation-sample");
        Assert.AreEqual(1, snapshot.Count);
        var current = repository.GetAllElements();
        Assert.AreEqual(2, current.Count);
        Assert.IsTrue(XNode.DeepEquals(expected, current.First()));
        Assert.AreEqual("revocation", current.Last().Name.LocalName);
    }

    /// <summary>
    /// Verifies that concurrent stores and snapshot reads retain every element without duplicates or lost entries.
    /// </summary>
    [TestMethod]
    public void ConcurrentStoresAndReadsAreSafe()
    {
        var repository = new InMemoryXmlRepository();
        const int count = 100;
        Parallel.For(0, count, index =>
        {
            repository.StoreElement(new XElement("key", new XAttribute("id", index)), $"key-{index}");
            var snapshot = repository.GetAllElements();
            Assert.AreEqual(snapshot.Count, snapshot.Select(element => (int)element.Attribute("id")!).Distinct().Count());
        });
        var ids = repository.GetAllElements().Select(element => (int)element.Attribute("id")!).Order().ToArray();
        CollectionAssert.AreEqual(Enumerable.Range(0, count).ToArray(), ids);
    }

    /// <summary>
    /// Verifies that the configured framework key manager stores keys in a host-local repository and a new host starts with no keys.
    /// </summary>
    [TestMethod]
    public void XmlKeyRingIsHostLocal()
    {
        var builder = CreateBuilder();
        using var first = builder.Services.BuildServiceProvider();
        using var second = builder.Services.BuildServiceProvider();
        var firstRepository = first.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository;
        var secondRepository = second.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository;
        Assert.AreSame(first.GetRequiredService<InMemoryXmlRepository>(), firstRepository);
        Assert.AreSame(second.GetRequiredService<InMemoryXmlRepository>(), secondRepository);
        Assert.AreNotSame(firstRepository, secondRepository);
        var manager = first.GetRequiredService<IKeyManager>();
        var now = DateTimeOffset.UtcNow;
        var key = manager.CreateNewKey(now, now.AddDays(90));
        Assert.AreEqual(key.KeyId, manager.GetAllKeys().Single().KeyId);
        Assert.AreEqual(1, firstRepository!.GetAllElements().Count);
        Assert.AreEqual(0, secondRepository!.GetAllElements().Count);
        Assert.AreEqual(0, second.GetRequiredService<IKeyManager>().GetAllKeys().Count);
    }

    /// <summary>
    /// Verifies that application protection still uses the ephemeral provider and protected values cannot be recovered by a new host.
    /// </summary>
    [TestMethod]
    public void ApplicationProtectionRemainsEphemeral()
    {
        var builder = CreateBuilder();
        using var first = builder.Services.BuildServiceProvider();
        using var second = builder.Services.BuildServiceProvider();
        var provider = first.GetRequiredService<IDataProtectionProvider>();
        Assert.IsInstanceOfType<EphemeralDataProtectionProvider>(provider);
        var protector = provider.CreateProtector("web-data-protection-test");
        var protectedValue = protector.Protect("test-value");
        Assert.AreEqual("test-value", protector.Unprotect(protectedValue));
        var otherProtector = second.GetRequiredService<IDataProtectionProvider>().CreateProtector("web-data-protection-test");
        Assert.Throws<CryptographicException>(() => otherProtector.Unprotect(protectedValue));
    }

    #endregion

    #region Private Methods

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        WebAdministrationHost.AddServices(builder.Services, builder.Configuration);
        return builder;
    }

    #endregion

    #region Test Classes

    #endregion
}
