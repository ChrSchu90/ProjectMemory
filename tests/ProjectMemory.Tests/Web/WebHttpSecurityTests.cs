namespace ProjectMemory.Tests.Web;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Database;
using ProjectMemory.Hosting;
using ProjectMemory.MemoryFiles;
using ProjectMemory.Project;
using ProjectMemory.Routing;
using ProjectMemory.Tests.Hosting;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Verifies the administration security boundary through real HTTP requests to isolated local listeners.
/// </summary>
[TestClass]
public sealed class WebHttpSecurityTests : ServerHostTestBase
{
    #region Static Fields

    private const string Password = "isolated-admin-password";
    private const string Initialization = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"web-test","version":"1"}}}""";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that actual socket ports isolate MCP and administration, native forms require valid antiforgery tokens, downloads enforce the same boundary and logout revokes the old cookie.
    /// </summary>
    /// <returns>A task completing after the full HTTP login and logout sequence on the isolated host.</returns>
    [TestMethod]
    public async Task HttpListenersIsolateRoutesAndProtectSessionLifecycle()
    {
        var root = Fixture.CreateRoot();
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            reservation.Start();
            var webPort = ((IPEndPoint)reservation.LocalEndpoint).Port;
            var webAddress = $"http://127.0.0.1:{webPort}";
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Production", ApplicationName = typeof(ServerHost).Assembly.GetName().Name, ContentRootPath = AppContext.BaseDirectory });
            builder.Configuration.Sources.Clear();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ProjectMemory:DataDirectory"] = root,
                ["ProjectMemory:McpUrl"] = $"http://127.0.0.1:{(webPort == 8000 ? 8001 : 8000)}",
                ["ProjectMemory:EnableWebInterface"] = "true",
                ["ProjectMemory:WebInterfaceUrl"] = webAddress,
                ["ProjectMemory:AdminPassword"] = Password
            });
            await using var app = await ServerHost.CreateAsync(builder);
            // The web port is part of the production route boundary. Only the test MCP listener may use port zero.
            app.Urls.Clear();
            app.Urls.Add("http://127.0.0.1:0");
            app.Urls.Add(webAddress);
            reservation.Stop();
            await app.StartAsync();
            try
            {
                var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
                var mcpAddress = addresses.Select(address => new Uri(address)).Single(address => address.Port != webPort);
                var cookies = new CookieContainer();
                using var web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, CookieContainer = cookies }) { BaseAddress = new Uri(webAddress), Timeout = TimeSpan.FromSeconds(30) };
                using var mcp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, CookieContainer = cookies }) { BaseAddress = mcpAddress, Timeout = TimeSpan.FromSeconds(30) };

                await VerifyListenerBoundaryAsync(web, mcp);
                await VerifyExternalNavigationAsync(web, mcp, false);
                var oldCookie = await SignInAndVerifyProtectionAsync(web, cookies);
                // HttpClient does not enforce browser SameSite cookie delivery. Verify the boundary with a valid session explicitly.
                await VerifyExternalNavigationAsync(web, mcp, true);
                // Even a valid browser session cannot make administration routes available on the MCP port.
                await VerifyStatusAsync(mcp, "/", HttpStatusCode.NotFound);
                await VerifyStatusAsync(mcp, "/login", HttpStatusCode.NotFound);
                await VerifyStatusAsync(mcp, "/note-editor.js", HttpStatusCode.NotFound);
                var downloadPath = await VerifyDownloadsAsync(web, mcp, app.Services, root);
                await SignOutAndVerifyRevocationAsync(web, oldCookie, downloadPath);
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            reservation.Stop();
            ContextOptions.ClearPool(Path.Combine(root, "ProjectMemory.db"));
            Directory.Delete(root, true);
        }
    }

    #endregion

    #region Private Methods

    private static async Task VerifyListenerBoundaryAsync(HttpClient web, HttpClient mcp)
    {
        await VerifyStatusAsync(mcp, "/health/live", HttpStatusCode.OK);
        await VerifyStatusAsync(mcp, "/health/ready", HttpStatusCode.OK);
        foreach (var path in new[] { "/", "/login", "/logout", "/note-editor.js", "/_blazor", "/_framework/blazor.web.js" })
        {
            await VerifyStatusAsync(mcp, path, HttpStatusCode.NotFound);
        }

        foreach (var path in new[] { "/health/live", "/health/ready" })
        {
            await VerifyStatusAsync(web, path, HttpStatusCode.NotFound);
        }

        using var accepted = await SendAsync(mcp, Initialization);
        Assert.AreEqual(HttpStatusCode.OK, accepted.StatusCode);
        using var rejected = await SendAsync(web, Initialization);
        Assert.AreEqual(HttpStatusCode.NotFound, rejected.StatusCode);
        using var anonymous = await web.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.AreEqual("/login", anonymous.Headers.Location?.OriginalString);
        await VerifyStatusAsync(web, "/note-editor.js", HttpStatusCode.Unauthorized);
        var download = $"/downloads/projects/{Guid.NewGuid():D}";
        await VerifyStatusAsync(web, download, HttpStatusCode.Unauthorized);
        await VerifyStatusAsync(web, download + "/note?path=note.md", HttpStatusCode.Unauthorized);
    }

    private static async Task VerifyExternalNavigationAsync(HttpClient web, HttpClient mcp, bool authenticated)
    {
        foreach (var site in new[] { "same-site", "cross-site" })
        {
            using var workspace = await NavigateAsync(web, "/", site);
            Assert.AreEqual(authenticated ? HttpStatusCode.OK : HttpStatusCode.Redirect, workspace.StatusCode);
            if (!authenticated)
            {
                Assert.AreEqual("/login", workspace.Headers.Location?.OriginalString);
            }

            using var login = await NavigateAsync(web, "/login", site);
            Assert.AreEqual(authenticated ? HttpStatusCode.Redirect : HttpStatusCode.OK, login.StatusCode);
            if (authenticated)
            {
                Assert.AreEqual("/", login.Headers.Location?.OriginalString);
            }
            else
            {
                ReadAntiforgeryToken(await login.Content.ReadAsStringAsync());
            }

            using var wrongListener = await NavigateAsync(mcp, "/", site);
            Assert.AreEqual(HttpStatusCode.NotFound, wrongListener.StatusCode);
            using var download = await NavigateAsync(web, $"/downloads/projects/{Guid.NewGuid():D}", site);
            Assert.AreEqual(HttpStatusCode.Forbidden, download.StatusCode);
        }
    }

    private static async Task<HttpResponseMessage> NavigateAsync(HttpClient client, string path, string site)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Sec-Fetch-Site", site);
        request.Headers.Add("Sec-Fetch-Mode", "navigate");
        request.Headers.Add("Sec-Fetch-Dest", "document");
        return await client.SendAsync(request);
    }

    private static async Task<string> SignInAndVerifyProtectionAsync(HttpClient web, CookieContainer cookies)
    {
        using var login = await web.GetAsync("/login");
        Assert.AreEqual(HttpStatusCode.OK, login.StatusCode);
        var csrf = ReadAntiforgeryToken(await login.Content.ReadAsStringAsync());
        using var missing = await PostFormAsync(web, "/login", null, Password);
        Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
        using var invalid = await PostFormAsync(web, "/login", "invalid-token", Password);
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var crossOrigin = await PostFormAsync(web, "/login", csrf, Password, "http://other.example.test");
        Assert.AreEqual(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
        Assert.IsNull(cookies.GetCookies(web.BaseAddress!)["ProjectMemoryAdmin"]);
        using var wrongPassword = await PostFormAsync(web, "/login", csrf, "incorrect-password");
        Assert.AreEqual(HttpStatusCode.Redirect, wrongPassword.StatusCode);
        Assert.AreEqual("/login?failed=1", wrongPassword.Headers.Location?.OriginalString);
        Assert.IsNull(cookies.GetCookies(web.BaseAddress!)["ProjectMemoryAdmin"]);
        using var valid = await PostFormAsync(web, "/login", csrf, Password);
        Assert.AreEqual(HttpStatusCode.Redirect, valid.StatusCode);
        Assert.AreEqual("/", valid.Headers.Location?.OriginalString);
        var cookie = cookies.GetCookies(web.BaseAddress!)["ProjectMemoryAdmin"];
        Assert.IsNotNull(cookie);
        Assert.IsTrue(cookie.HttpOnly);
        Assert.IsFalse(cookie.Secure);
        return cookie.Value;
    }

    private static async Task SignOutAndVerifyRevocationAsync(HttpClient web, string oldCookie, string downloadPath)
    {
        using var workspace = await web.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.OK, workspace.StatusCode);
        var html = await workspace.Content.ReadAsStringAsync();
        StringAssert.Contains(html, "id=\"pm-logout\"");
        var csrf = ReadAntiforgeryToken(html);
        using var missing = await PostFormAsync(web, "/logout", null);
        Assert.AreEqual(HttpStatusCode.BadRequest, missing.StatusCode);
        using var invalid = await PostFormAsync(web, "/logout", "invalid-token");
        Assert.AreEqual(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var crossOrigin = await PostFormAsync(web, "/logout", csrf, origin: "http://other.example.test");
        Assert.AreEqual(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
        using var stillAuthenticated = await web.GetAsync("/login");
        Assert.AreEqual(HttpStatusCode.Redirect, stillAuthenticated.StatusCode);
        Assert.AreEqual("/", stillAuthenticated.Headers.Location?.OriginalString);
        using var logout = await PostFormAsync(web, "/logout", csrf);
        Assert.AreEqual(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.AreEqual("/login", logout.Headers.Location?.OriginalString);
        await VerifyStatusAsync(web, "/note-editor.js", HttpStatusCode.Unauthorized);
        // Replay the exact previously issued ticket, rather than relying on the browser deleting its cookie.
        using var replay = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false }) { BaseAddress = web.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        replay.DefaultRequestHeaders.Add("Cookie", $"ProjectMemoryAdmin={oldCookie}");
        using var revoked = await replay.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.Redirect, revoked.StatusCode);
        Assert.AreEqual("/login", revoked.Headers.Location?.OriginalString);
        await VerifyStatusAsync(replay, "/note-editor.js", HttpStatusCode.Unauthorized);
        await VerifyStatusAsync(replay, downloadPath, HttpStatusCode.Unauthorized);
        await VerifyStatusAsync(replay, downloadPath + "/note?path=Overview.md", HttpStatusCode.Unauthorized);
    }

    private static async Task<string> VerifyDownloadsAsync(HttpClient web, HttpClient mcp, IServiceProvider services, string root)
    {
        var projects = services.GetRequiredService<ProjectManager>();
        var memories = services.GetRequiredService<MemoryFileStore>();
        var primary = await projects.CreateProjectAsync("local:download-first", "Download example");
        var other = await projects.CreateProjectAsync("local:download-other", "Other / project");
        Assert.IsTrue(primary.Ok);
        Assert.IsTrue(other.Ok);
        var id = primary.Data!.ProjectId;
        var otherId = other.Data!.ProjectId;
        var token = CancellationToken.None;
        const string nested = "Folder/Résumé.md";
        const string original = "\uFEFF# Résumé\r\nSecond line\rThird line\nNo final newline";
        var bytes = Encoding.UTF8.GetBytes(original);
        memories.Write(id, nested, original, null, token);
        memories.Write(id, "Overview.md", "Overview\n", null, token);
        File.WriteAllText(Path.Combine(root, "projects", id.ToString("D"), "ignored.txt"), "not a note");

        var download = $"/downloads/projects/{id:D}";
        var note = download + "/note?path=" + Uri.EscapeDataString(nested);
        var otherDownload = $"/downloads/projects/{otherId:D}";
        // A registered project without a materialized note directory still has a valid empty ZIP.
        using (var response = await web.GetAsync(otherDownload))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual($"project-{otherId:D}.zip", response.Content.Headers.ContentDisposition?.FileNameStar);
            using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
            Assert.HasCount(0, archive.Entries);
        }

        memories.Write(otherId, "Other.md", "Private to the other project", null, token);

        using (var response = await web.GetAsync(note))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("text/markdown", response.Content.Headers.ContentType?.MediaType);
            Assert.AreEqual("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.AreEqual("Résumé.md", response.Content.Headers.ContentDisposition?.FileNameStar);
            Assert.IsTrue(response.Headers.CacheControl?.NoStore);
            CollectionAssert.AreEqual(bytes, await response.Content.ReadAsByteArrayAsync());
        }

        using (var response = await web.GetAsync(download))
        {
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.AreEqual("application/zip", response.Content.Headers.ContentType?.MediaType);
            Assert.AreEqual("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
            Assert.AreEqual("Download example.zip", response.Content.Headers.ContentDisposition?.FileNameStar);
            Assert.IsTrue(response.Headers.CacheControl?.NoStore);
            using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read);
            CollectionAssert.AreEquivalent(new[] { nested, "Overview.md" }, archive.Entries.Select(entry => entry.FullName).ToArray());
            using var entry = archive.GetEntry(nested)!.Open();
            using var content = new MemoryStream();
            await entry.CopyToAsync(content);
            CollectionAssert.AreEqual(bytes, content.ToArray());
            using var overview = new StreamReader(archive.GetEntry("Overview.md")!.Open());
            Assert.AreEqual("Overview\n", await overview.ReadToEndAsync());
        }

        await VerifyStatusAsync(web, download + "/note?path=Other.md", HttpStatusCode.NotFound);
        await VerifyStatusAsync(web, download + "/note?path=..%2FOther.md", HttpStatusCode.BadRequest);
        await VerifyStatusAsync(web, download + "/note?path=ignored.txt", HttpStatusCode.BadRequest);
        await VerifyStatusAsync(mcp, download, HttpStatusCode.NotFound);
        await VerifyStatusAsync(mcp, note, HttpStatusCode.NotFound);
        await VerifyStatusAsync(web, $"/downloads/projects/{Guid.NewGuid():D}", HttpStatusCode.NotFound);
        using (var crossOrigin = new HttpRequestMessage(HttpMethod.Get, download))
        {
            crossOrigin.Headers.Add("Origin", "http://other.example.test");
            using var rejected = await web.SendAsync(crossOrigin);
            Assert.AreEqual(HttpStatusCode.Forbidden, rejected.StatusCode);
        }

        // A damaged managed note must fail the export instead of being silently omitted.
        var damaged = Path.Combine(root, "projects", id.ToString("D"), "Damaged.md");
        File.WriteAllBytes(damaged, [0xff]);
        await VerifyStatusAsync(web, download + "/note?path=Damaged.md", HttpStatusCode.BadRequest);
        await VerifyStatusAsync(web, download, HttpStatusCode.BadRequest);
        File.Delete(damaged);
        await VerifyStatusAsync(web, download, HttpStatusCode.OK);

        Assert.IsTrue((await projects.SetStatusByIdAsync(id, ProjectStatus.Archived, token, () => { })).Ok);
        await VerifyStatusAsync(web, download, HttpStatusCode.Conflict);
        await VerifyStatusAsync(web, note, HttpStatusCode.Conflict);
        Assert.IsTrue((await projects.SetStatusByIdAsync(id, ProjectStatus.Active, token, () => { })).Ok);
        await VerifyStatusAsync(web, note, HttpStatusCode.OK);
        // Bound total uncompressed bytes even when highly compressible Markdown would make a tiny ZIP.
        var large = new string('x', MemoryFileStore.MaximumBytes);
        for (var index = 0; index < 64; index++)
        {
            memories.Write(otherId, $"Large-{index:D2}.md", large, null, token);
        }

        await VerifyStatusAsync(web, otherDownload, HttpStatusCode.RequestEntityTooLarge);
        // A failed archive must release its export admission for another valid project.
        await VerifyStatusAsync(web, download, HttpStatusCode.OK);
        await using (var database = await services.GetRequiredService<IDbContextFactory<ProjectMemoryDbContext>>().CreateDbContextAsync())
        {
            await database.RoutingProjects.Where(row => row.MemoryProjectId == id).ExecuteUpdateAsync(update => update.SetProperty(row => row.DeletionPending, true));
        }

        await VerifyStatusAsync(web, download, HttpStatusCode.Conflict);
        await VerifyStatusAsync(web, note, HttpStatusCode.Conflict);
        return otherDownload;
    }

    private static async Task VerifyStatusAsync(HttpClient client, string path, HttpStatusCode expected)
    {
        using var response = await client.GetAsync(path);
        Assert.AreEqual(expected, response.StatusCode, path);
    }

    private static string ReadAntiforgeryToken(string html)
    {
        var token = Regex.Match(html, "<input\\b(?=[^>]*\\bname=\"__RequestVerificationToken\")[^>]*\\bvalue=\"([^\"]+)\"[^>]*>", RegexOptions.CultureInvariant);
        Assert.IsTrue(token.Success, "The rendered form must contain an antiforgery token.");
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, string? csrf, string? password = null, string? origin = null)
    {
        var values = new Dictionary<string, string>();
        if (csrf is not null)
        {
            values.Add("__RequestVerificationToken", csrf);
        }

        if (password is not null)
        {
            values.Add("password", password);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(values) };
        request.Headers.Add("Origin", origin ?? client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        return await client.SendAsync(request);
    }

    #endregion

    #region Test Classes

    #endregion
}
