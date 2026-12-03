namespace ProjectMemory.Tests.Web;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ProjectMemory.Configuration;
using ProjectMemory.Hosting;
using ProjectMemory.Web;
using ProjectMemory.Web.Authentication;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

/// <summary>
/// Verifies the opt-in listener configuration, browser origin boundary and server-owned sessions.
/// </summary>
[TestClass]
public sealed class WebSecurityTests
{
    #region Static Fields

    private const string Password = "test-password-123";

    #endregion

    #region Private Fields

    #endregion

    #region Test Constructors

    #endregion

    #region Test Preparation

    #endregion

    #region Tests

    /// <summary>
    /// Verifies that the web listener is opt-in and both listeners use their application-owned URLs.
    /// </summary>
    /// <param name="enabled">Whether the administration listener is enabled.</param>
    /// <param name="expected">The expected HTTP listener addresses.</param>
    [TestMethod]
    [DataRow(false, "http://0.0.0.0:9000")]
    [DataRow(true, "http://0.0.0.0:9000;http://127.0.0.1:8081")]
    public void ListenerIsOptInAndUsesConfiguredUrls(bool enabled, string expected)
    {
        var builder = CreateBuilder(new() { ["urls"] = "http://127.0.0.1:9999", ["DOTNET_RUNNING_IN_CONTAINER"] = "true" });
        ServerListeners.Configure(builder, new ProjectMemoryOptions { McpUrl = "http://0.0.0.0:9000", EnableWebInterface = enabled, WebInterfaceUrl = "http://127.0.0.1:8081/" });
        Assert.AreEqual(expected, builder.Configuration["urls"]);
    }

    /// <summary>
    /// Verifies that conflicting Kestrel endpoint configuration is rejected even with the web interface disabled.
    /// </summary>
    /// <param name="enabled">Whether administration is enabled.</param>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExplicitKestrelEndpointsAreRejected(bool enabled)
    {
        var builder = CreateBuilder(new() { ["Kestrel:Endpoints:Transport:Url"] = "http://127.0.0.1:9000" });
        Assert.Throws<OptionsValidationException>(() => ServerListeners.Configure(builder, new ProjectMemoryOptions { EnableWebInterface = enabled }));
    }

    /// <summary>
    /// Verifies that invalid, ambiguous or unsupported listener URLs fail before startup.
    /// </summary>
    /// <param name="mcpUrl">The configured MCP base URL.</param>
    /// <param name="webUrl">The configured web base URL.</param>
    [TestMethod]
    [DataRow("", "http://127.0.0.1:8080")]
    [DataRow("https://127.0.0.1:8000", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:0", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:65536", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000/mcp", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000/MCP", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000/mcp/", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000/a/..", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000?x=1", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000#fragment", "http://127.0.0.1:8080")]
    [DataRow("http://user:password@127.0.0.1:8000", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000;http://127.0.0.1:8001", "http://127.0.0.1:8080")]
    [DataRow("http://example.org:8000", "http://127.0.0.1:8080")]
    [DataRow("http://*:8000", "http://127.0.0.1:8080")]
    [DataRow("http://127.1:8000", "http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000", "https://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000", "http://127.0.0.1:8080/admin")]
    [DataRow("http://127.0.0.1:8000", "http://127.0.0.1:8080/mcp")]
    [DataRow("http://127.0.0.1:8000", "http://127.0.0.1")]
    [DataRow("http://127.0.0.1:8000", "http://0.0.0.0:8000")]
    public void InvalidOrConflictingUrlsAreRejected(string mcpUrl, string webUrl)
    {
        var builder = CreateBuilder(new());
        Assert.Throws<OptionsValidationException>(() => ServerListeners.Configure(builder, new ProjectMemoryOptions { McpUrl = mcpUrl, EnableWebInterface = true, WebInterfaceUrl = webUrl }));
    }

    /// <summary>
    /// Verifies that explicit ports, localhost, IPv6 and optional trailing slashes remain valid.
    /// </summary>
    /// <param name="mcpUrl">The configured MCP base URL.</param>
    /// <param name="webUrl">The configured web base URL.</param>
    /// <param name="expected">The expected HTTP listener addresses.</param>
    [TestMethod]
    [DataRow("http://localhost:80", "http://127.0.0.1:65535", "http://localhost:80;http://127.0.0.1:65535")]
    [DataRow("http://[::]:8000/", "http://[::1]:8080", "http://[::]:8000;http://[::1]:8080")]
    [DataRow("http://127.0.0.1:8000", "http://127.0.0.1:8080", "http://127.0.0.1:8000;http://127.0.0.1:8080")]
    [DataRow("http://127.0.0.1:8000/", "http://127.0.0.1:8080/", "http://127.0.0.1:8000;http://127.0.0.1:8080")]
    public void ValidUrlsRetainExplicitBindAddresses(string mcpUrl, string webUrl, string expected)
    {
        var builder = CreateBuilder(new());
        ServerListeners.Configure(builder, new ProjectMemoryOptions { McpUrl = mcpUrl, EnableWebInterface = true, WebInterfaceUrl = webUrl });
        Assert.AreEqual(expected, builder.Configuration["urls"]);
    }

    /// <summary>
    /// Verifies that an inactive web URL does not reserve its port.
    /// </summary>
    [TestMethod]
    public void DisabledWebListenerDoesNotReservePort()
    {
        var builder = CreateBuilder(new());
        ServerListeners.Configure(builder, new ProjectMemoryOptions { McpUrl = "http://127.0.0.1:8080" });
        Assert.AreEqual("http://127.0.0.1:8080", builder.Configuration["urls"]);
    }

    /// <summary>
    /// Verifies that an invalid configured web URL is rejected even while administration is disabled.
    /// </summary>
    [TestMethod]
    public void DisabledWebListenerStillValidatesUrl()
    {
        var builder = CreateBuilder(new());
        Assert.Throws<OptionsValidationException>(() => ServerListeners.Configure(builder, new ProjectMemoryOptions { WebInterfaceUrl = "https://127.0.0.1:8080" }));
    }

    /// <summary>
    /// Verifies that actual local socket ports, not URL host or supplied headers, select the transport boundary.
    /// </summary>
    [TestMethod]
    public void ListenersDoNotExposeEachOthersRoutes()
    {
        foreach (var path in new[] { "/", "/login", "/logout", "/_blazor", "/_framework/blazor.web.js", "/_content/MudBlazor/MudBlazor.min.css", "/ProjectMemory.styles.css", "/note-editor.js", "/_content/BlazorMonaco/jsInterop.js", "/_content/BlazorMonaco/lib/monaco-editor/min/vs/editor/editor.main.js" })
        {
            Assert.IsFalse(WebRequestBoundary.IsAllowed(8000, 8080, path));
            Assert.IsTrue(WebRequestBoundary.IsAllowed(8080, 8080, path));
        }

        foreach (var path in new[] { "/mcp", "/MCP/", "/health/live", "/health/ready" })
        {
            Assert.IsTrue(WebRequestBoundary.IsAllowed(8000, 8080, path));
            Assert.IsFalse(WebRequestBoundary.IsAllowed(8080, 8080, path));
        }
    }

    /// <summary>
    /// Verifies that only the login form and its two stylesheets can be requested before authentication.
    /// </summary>
    /// <param name="method">The HTTP request method.</param>
    /// <param name="path">The requested path.</param>
    /// <param name="allowed">Whether the request requires no authenticated session.</param>
    [TestMethod]
    [DataRow("GET", "/login", true)]
    [DataRow("POST", "/login", true)]
    [DataRow("PUT", "/login", false)]
    [DataRow("GET", "/ProjectMemory.styles.css", true)]
    [DataRow("HEAD", "/ProjectMemory.styles.css", true)]
    [DataRow("GET", "/_content/MudBlazor/MudBlazor.min.css", true)]
    [DataRow("HEAD", "/_content/MudBlazor/MudBlazor.min.css", true)]
    [DataRow("POST", "/ProjectMemory.styles.css", false)]
    [DataRow("GET", "/ProjectMemory.styles.css/other", false)]
    [DataRow("GET", "/administration.css", false)]
    [DataRow("GET", "/other.styles.css", false)]
    [DataRow("GET", "/_content/OtherLibrary/Other.styles.css", false)]
    [DataRow("GET", "/_content/MudBlazor/MudBlazor.min.js", false)]
    [DataRow("GET", "/_framework/blazor.web.js", false)]
    [DataRow("GET", "/note-editor.js", false)]
    [DataRow("GET", "/downloads/projects/00000000-0000-0000-0000-000000000001", false)]
    [DataRow("GET", "/downloads/projects/00000000-0000-0000-0000-000000000001/note", false)]
    [DataRow("GET", "/_content/BlazorMonaco/jsInterop.js", false)]
    [DataRow("GET", "/_content/BlazorMonaco/lib/monaco-editor/min/vs/loader.js", false)]
    [DataRow("GET", "/_content/BlazorMonaco/lib/monaco-editor/min/vs/editor/editor.main.js", false)]
    [DataRow("GET", "/_blazor", false)]
    [DataRow("POST", "/_blazor/negotiate", false)]
    [DataRow("POST", "/logout", false)]
    [DataRow("GET", "/", false)]
    public void AnonymousRequestsAreLimitedToLoginAndStylesheets(string method, string path, bool allowed)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        Assert.AreEqual(allowed, WebRequestBoundary.IsAnonymousRequest(context.Request));
        Assert.IsFalse(WebRequestBoundary.IsAllowed(8000, 8080, context.Request.Path));
    }

    /// <summary>
    /// Verifies that the anonymous sign-in endpoint renders a native form with an antiforgery token and no client scripts.
    /// </summary>
    /// <param name="scheme">The browser request scheme.</param>
    /// <param name="failed">Whether the request follows a failed sign-in attempt.</param>
    [TestMethod]
    [DataRow("http", true)]
    [DataRow("https", false)]
    public async Task LoginRendersProtectedFormWithoutCircuitAsync(string scheme, bool failed)
    {
        var builder = CreateBuilder(new());
        builder.Services.AddSingleton(Options.Create(new ProjectMemoryOptions { AdminPassword = Password }));
        WebAdministrationHost.AddServices(builder.Services, builder.Configuration);
        await using var app = builder.Build();
        AdminLoginEndpoints.Map(app);
        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText == "/login" && candidate.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(HttpMethods.Get));
        await using var scope = app.Services.CreateAsyncScope();
        await using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.SetEndpoint(endpoint);
        context.Request.Method = HttpMethods.Get;
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString("localhost", 8080);
        context.Request.Path = "/login";
        context.Request.QueryString = failed ? new QueryString("?failed=1") : QueryString.Empty;
        context.Response.Body = body;

        await endpoint.RequestDelegate!(context);

        var html = Encoding.UTF8.GetString(body.ToArray());
        Assert.AreEqual(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.IsTrue(context.Response.ContentType?.StartsWith("text/html", StringComparison.Ordinal));
        Assert.IsTrue(context.Response.Headers.SetCookie.ToString().Contains("ProjectMemoryCsrf=", StringComparison.Ordinal));
        Assert.IsTrue(Regex.IsMatch(html, @"<title(?:\s+[^>]*)?>\s*Project Memory - Sign in\s*</title>", RegexOptions.CultureInvariant));
        Assert.IsTrue(html.Contains(">Project Memory</", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("method=\"post\"", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("action=\"/login\"", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("name=\"__RequestVerificationToken\"", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("name=\"password\"", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("type=\"submit\"", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("mud-theme-provider", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("/_content/MudBlazor/MudBlazor.min.css", StringComparison.Ordinal));
        Assert.IsTrue(html.Contains("/ProjectMemory.styles.css", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("/administration.css", StringComparison.Ordinal));
        Assert.AreEqual(failed, html.Contains("Sign-in failed.", StringComparison.Ordinal));
        Assert.AreEqual(scheme == "http", html.Contains("This HTTP connection is not encrypted.", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("<script", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(html.Contains(Password, StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that the response policy preserves the Origin of same-origin form submissions without disclosing referrers to other origins.
    /// </summary>
    [TestMethod]
    public void ResponsePolicyPreservesSameOriginFormSubmissions()
    {
        var context = new DefaultHttpContext();
        WebRequestBoundary.ApplyResponseHeaders(context.Response);
        Assert.AreEqual("same-origin", context.Response.Headers["Referrer-Policy"].ToString());
    }

    /// <summary>
    /// Verifies that the browser image policy limits network images to HTTPS or the application origin.
    /// </summary>
    [TestMethod]
    public void ResponsePolicyRestrictsImageSources()
    {
        var context = new DefaultHttpContext();
        WebRequestBoundary.ApplyResponseHeaders(context.Response);
        StringAssert.Contains(context.Response.Headers["Content-Security-Policy"].ToString(), "img-src 'self' https: data: blob:");
    }

    /// <summary>
    /// Verifies that mutating browser requests and WebSocket upgrades require the exact effective origin for both HTTP and HTTPS.
    /// </summary>
    /// <param name="scheme">The effective browser request scheme.</param>
    /// <param name="defaultPort">The scheme's default port.</param>
    [TestMethod]
    [DataRow("http", 80)]
    [DataRow("https", 443)]
    public void UnsafeRequestsAndUpgradesRequireSameOrigin(string scheme, int defaultPort)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Scheme = scheme;
        request.Host = new HostString("admin.example.test");
        request.Method = HttpMethods.Post;
        var origin = $"{scheme}://admin.example.test";
        var otherScheme = scheme == "http" ? "https" : "http";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers["Sec-Fetch-Site"] = "same-origin";
        request.Headers.Origin = "null";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = origin;
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{origin}:{defaultPort}";
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{otherScheme}://admin.example.test";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{scheme}://other.example.test";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{origin}:6190";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Host = new HostString("admin.example.test", 6190);
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = origin;
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{origin}:6190";
        request.Headers["Sec-Fetch-Site"] = "same-site";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Remove("Origin");
        request.Headers.Remove("Sec-Fetch-Site");
        request.Method = HttpMethods.Get;
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Upgrade = "websocket";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{origin}:6190";
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
    }

    /// <summary>
    /// Verifies that external document navigation can open the workspace and login page without bypassing the origin check.
    /// </summary>
    /// <param name="scheme">The effective browser request scheme.</param>
    /// <param name="site">The relationship between the initiating page and the administration origin.</param>
    /// <param name="path">The requested page.</param>
    [TestMethod]
    [DataRow("http", "same-site", "/")]
    [DataRow("http", "cross-site", "/login")]
    [DataRow("https", "same-site", "/login")]
    [DataRow("https", "cross-site", "/")]
    public void ExternalPageNavigationRetainsOriginValidation(string scheme, string site, string path)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Scheme = scheme;
        request.Host = new HostString("admin.example.test");
        request.Method = HttpMethods.Get;
        request.Path = path;
        request.Headers["Sec-Fetch-Site"] = site;
        request.Headers["Sec-Fetch-Mode"] = "navigate";
        request.Headers["Sec-Fetch-Dest"] = "document";
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{scheme}://admin.example.test";
        Assert.IsTrue(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{scheme}://other.example.test";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = "null";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Remove("Origin");
        request.Headers.Upgrade = "websocket";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Headers.Origin = $"{scheme}://admin.example.test";
        Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request));
    }

    /// <summary>
    /// Verifies that external requests other than top-level GET navigation to the two pages remain forbidden.
    /// </summary>
    /// <param name="method">The HTTP request method.</param>
    /// <param name="path">The requested path.</param>
    /// <param name="mode">The Fetch Metadata request mode, or an empty string when absent.</param>
    /// <param name="destination">The Fetch Metadata destination, or an empty string when absent.</param>
    [TestMethod]
    [DataRow("POST", "/login", "navigate", "document")]
    [DataRow("POST", "/logout", "navigate", "document")]
    [DataRow("HEAD", "/", "navigate", "document")]
    [DataRow("GET", "/", "cors", "empty")]
    [DataRow("GET", "/login", "no-cors", "empty")]
    [DataRow("GET", "/", "navigate", "iframe")]
    [DataRow("GET", "/login", "navigate", "frame")]
    [DataRow("GET", "/", "", "")]
    [DataRow("GET", "/login", "navigate", "")]
    [DataRow("GET", "/", "", "document")]
    [DataRow("GET", "/", "navigate,cors", "document")]
    [DataRow("GET", "/login", "navigate", "document,iframe")]
    [DataRow("GET", "/_blazor", "navigate", "document")]
    [DataRow("GET", "/note-editor.js", "navigate", "document")]
    [DataRow("GET", "/downloads/projects/00000000-0000-0000-0000-000000000001", "navigate", "document")]
    [DataRow("GET", "/downloads/projects/00000000-0000-0000-0000-000000000001/note", "navigate", "document")]
    [DataRow("GET", "/login/other", "navigate", "document")]
    public void ExternalNonPageRequestsRemainForbidden(string method, string path, string mode, string destination)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Scheme = "https";
        request.Host = new HostString("admin.example.test");
        request.Method = method;
        request.Path = path;
        if (mode.Length != 0)
        {
            request.Headers["Sec-Fetch-Mode"] = mode;
        }

        if (destination.Length != 0)
        {
            request.Headers["Sec-Fetch-Dest"] = destination;
        }

        foreach (var site in new[] { "same-site", "cross-site" })
        {
            request.Headers["Sec-Fetch-Site"] = site;
            request.Headers.Remove("Origin");
            Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request), site);
            request.Headers.Origin = "https://admin.example.test";
            Assert.IsFalse(WebRequestBoundary.IsAllowedBrowserRequest(request), site);
        }
    }

    /// <summary>
    /// Verifies that HTTP and HTTPS navigation and same-origin forms are supported while other schemes are rejected.
    /// </summary>
    /// <param name="scheme">The effective browser request scheme.</param>
    /// <param name="allowed">Whether the scheme is supported.</param>
    [TestMethod]
    [DataRow("http", true)]
    [DataRow("https", true)]
    [DataRow("ftp", false)]
    public void OnlyHttpAndHttpsRequestsAreAllowed(string scheme, bool allowed)
    {
        var context = new DefaultHttpContext();
        var request = context.Request;
        request.Scheme = scheme;
        request.Host = new HostString("localhost", 6190);
        request.Method = HttpMethods.Get;
        Assert.AreEqual(allowed, WebRequestBoundary.IsAllowedBrowserRequest(request));
        request.Method = HttpMethods.Post;
        request.Headers.Origin = $"{scheme}://localhost:6190";
        Assert.AreEqual(allowed, WebRequestBoundary.IsAllowedBrowserRequest(request));
    }

    /// <summary>
    /// Verifies that authentication and antiforgery cookies support HTTP while remaining Secure on HTTPS requests.
    /// </summary>
    [TestMethod]
    public void CookiesRespectRequestScheme()
    {
        var builder = CreateBuilder(new());
        WebAdministrationHost.AddServices(builder.Services, builder.Configuration);
        using var services = builder.Services.BuildServiceProvider();
        var authentication = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AdminSessions.Scheme).Cookie;
        var antiforgery = services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.Cookie;
        Assert.AreEqual("ProjectMemoryAdmin", authentication.Name);
        Assert.AreEqual("ProjectMemoryCsrf", antiforgery.Name);
        var context = new DefaultHttpContext();
        foreach (var cookie in new[] { authentication, antiforgery })
        {
            Assert.AreEqual(CookieSecurePolicy.SameAsRequest, cookie.SecurePolicy);
            context.Request.Scheme = "http";
            var http = cookie.Build(context);
            Assert.IsFalse(http.Secure);
            Assert.IsTrue(http.HttpOnly);
            Assert.AreEqual(SameSiteMode.Strict, http.SameSite);
            Assert.AreEqual("/", http.Path);
            Assert.IsNull(http.Domain);
            context.Request.Scheme = "https";
            var https = cookie.Build(context);
            Assert.IsTrue(https.Secure);
            Assert.IsTrue(https.HttpOnly);
            Assert.AreEqual(SameSiteMode.Strict, https.SameSite);
            Assert.AreEqual("/", https.Path);
            Assert.IsNull(https.Domain);
        }
    }

    /// <summary>
    /// Verifies that HTTPS forwarded by a trusted proxy enables Secure cookies and validates the external origin, while untrusted peers cannot assert HTTPS.
    /// </summary>
    /// <param name="peerAddress">The immediate upstream peer address.</param>
    /// <param name="trusted">Whether the peer is trusted to forward the scheme.</param>
    [TestMethod]
    [DataRow("127.0.0.1", true)]
    [DataRow("172.20.0.5", true)]
    [DataRow("172.20.0.6", false)]
    public void ForwardedHttpsRequiresTrustedProxy(string peerAddress, bool trusted)
    {
        var builder = CreateBuilder(new() { ["ForwardedHeaders:KnownProxies:0"] = "172.20.0.5" });
        WebAdministrationHost.AddServices(builder.Services, builder.Configuration);
        using var services = builder.Services.BuildServiceProvider();
        var forwarding = services.GetRequiredService<ForwardedHeadersOptions>();
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(forwarding));
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peerAddress);
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("admin.example.test");
        context.Request.Method = HttpMethods.Post;
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers.Origin = "https://admin.example.test";
        middleware.ApplyForwarders(context);
        Assert.AreEqual(trusted ? "https" : "http", context.Request.Scheme);
        Assert.AreEqual(trusted, WebRequestBoundary.IsAllowedBrowserRequest(context.Request));
        var authentication = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(AdminSessions.Scheme).Cookie;
        var antiforgery = services.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.Cookie;
        Assert.AreEqual(trusted, authentication.Build(context).Secure);
        Assert.AreEqual(trusted, antiforgery.Build(context).Secure);
    }

    /// <summary>
    /// Verifies that only password-authenticated, unexpired and non-revoked server-owned sessions are valid.
    /// </summary>
    [TestMethod]
    public void SessionExpiresAndRevokes()
    {
        var clock = new TestClock();
        var sessions = CreateSessions(clock);
        Assert.IsFalse(sessions.IsValid(new ClaimsPrincipal(new ClaimsIdentity())));
        var first = sessions.SignIn(Password).Principal!;
        Assert.IsTrue(sessions.IsValid(first));
        sessions.Revoke(first);
        Assert.IsFalse(sessions.IsValid(first));
        var second = sessions.SignIn(Password).Principal!;
        clock.Advance(TimeSpan.FromHours(8));
        Assert.IsFalse(sessions.IsValid(second));
        Assert.IsFalse(CreateSessions(clock).IsValid(second));
    }

    /// <summary>
    /// Verifies that repeated failed password attempts throttle the next login and later expire.
    /// </summary>
    [TestMethod]
    public void FailedAttemptsAreBounded()
    {
        var clock = new TestClock();
        var sessions = CreateSessions(clock);
        for (var i = 0; i < 5; i++)
        {
            Assert.IsNull(sessions.SignIn("incorrect-password").Principal);
        }

        Assert.IsTrue(sessions.SignIn(Password).Throttled);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.IsNotNull(sessions.SignIn(Password).Principal);
        Assert.IsFalse(AdminSessions.ValidPassword(null));
        Assert.IsFalse(AdminSessions.ValidPassword("abc"));
        Assert.IsTrue(AdminSessions.ValidPassword("test"));
        Assert.IsTrue(AdminSessions.ValidPassword(Password));
    }

    #endregion

    #region Private Methods

    private static WebApplicationBuilder CreateBuilder(Dictionary<string, string?> configuration)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(configuration);
        return builder;
    }

    private static AdminSessions CreateSessions(TimeProvider clock)
    {
        return new AdminSessions(Options.Create(new ProjectMemoryOptions { AdminPassword = Password }), clock);
    }

    #endregion

    #region Test Classes

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => _now;

        /// <summary>Advances the deterministic test clock.</summary>
        /// <param name="duration">Elapsed time.</param>
        internal void Advance(TimeSpan duration) => _now += duration;
    }

    #endregion
}
