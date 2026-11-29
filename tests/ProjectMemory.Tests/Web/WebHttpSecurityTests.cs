namespace ProjectMemory.Tests.Web;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Database;
using ProjectMemory.Hosting;
using ProjectMemory.Tests.Hosting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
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
    /// Verifies that actual socket ports isolate MCP and administration, native forms require valid antiforgery tokens and logout revokes the old cookie.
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
                var oldCookie = await SignInAndVerifyProtectionAsync(web, cookies);
                // Even a valid browser session cannot make administration routes available on the MCP port.
                await VerifyStatusAsync(mcp, "/", HttpStatusCode.NotFound);
                await VerifyStatusAsync(mcp, "/login", HttpStatusCode.NotFound);
                await VerifyStatusAsync(mcp, "/note-editor.js", HttpStatusCode.NotFound);
                await SignOutAndVerifyRevocationAsync(web, oldCookie);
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

    private static async Task SignOutAndVerifyRevocationAsync(HttpClient web, string oldCookie)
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
