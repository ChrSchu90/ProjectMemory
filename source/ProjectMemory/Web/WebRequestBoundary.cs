namespace ProjectMemory.Web;

using Microsoft.AspNetCore.Http;
using System;

/// <summary>
/// Classifies requests by the actual local socket and validates browser origins against the effective request scheme and host.
/// </summary>
internal static class WebRequestBoundary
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
    /// Checks the route against its transport listener.
    /// </summary>
    /// <param name="localPort">The actual Kestrel connection port.</param>
    /// <param name="webPort">The configured administration port.</param>
    /// <param name="path">The server-normalized HTTP path.</param>
    /// <returns>Whether the route belongs to this listener.</returns>
    internal static bool IsAllowed(int localPort, int webPort, PathString path)
    {
        var transport = path.StartsWithSegments("/mcp") || path.StartsWithSegments("/health");
        return localPort == webPort ? !transport : transport;
    }

    /// <summary>
    /// Checks whether an unauthenticated browser may access the login route or an explicitly allowed public asset.
    /// </summary>
    /// <param name="request">The request after the listener and browser origin checks.</param>
    /// <returns>Whether the request is needed before authentication.</returns>
    internal static bool IsAnonymousRequest(HttpRequest request)
    {
        if (request.Path == "/login")
            return HttpMethods.IsGet(request.Method) || HttpMethods.IsPost(request.Method);

        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            return false;

        // Use exact asset paths rather than granting access to the entire static asset directory.
        return request.Path == "/_content/MudBlazor/MudBlazor.min.css"
               || request.Path == "/ProjectMemory.styles.css"
               || request.Path == "/favicon.svg";
    }

    /// <summary>
    /// Applies the security headers for administration responses.
    /// </summary>
    /// <param name="response">The outgoing administration response.</param>
    internal static void ApplyResponseHeaders(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        // The no-referrer policy turns the Origin of ordinary form POSTs into null.
        response.Headers["Referrer-Policy"] = "same-origin";
        response.Headers["Content-Security-Policy"] = "frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'; img-src 'self' https: data: blob:";
    }

    /// <summary>
    /// Accepts HTTP or HTTPS and rejects cross-origin browser operations except top-level GET navigation to the workspace or login page.
    /// </summary>
    /// <param name="request">The browser request; the reverse proxy must preserve its external Host.</param>
    /// <returns>Whether the browser request uses an allowed scheme and is same-origin or an origin-free safe navigation.</returns>
    internal static bool IsAllowedBrowserRequest(HttpRequest request)
    {
        if (!request.IsHttps && !string.Equals(request.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            return false;
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        var upgrade = request.Headers.ContainsKey("Upgrade") || request.HttpContext.WebSockets.IsWebSocketRequest;
        if (site is "cross-site" or "same-site")
        {
            // External links may navigate to the workspace or login page, but not to other endpoints or embedded documents.
            if (upgrade || !HttpMethods.IsGet(request.Method) || (request.Path != "/" && request.Path != "/login")
                || request.Headers["Sec-Fetch-Mode"].ToString() != "navigate" || request.Headers["Sec-Fetch-Dest"].ToString() != "document")
                return false;
        }

        var origins = request.Headers.Origin;
        var requireOrigin = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) || upgrade;
        if (origins.Count == 0)
            return !requireOrigin;
        return origins.Count == 1 && Uri.TryCreate(origins[0], UriKind.Absolute, out var origin)
            && string.Equals(origin.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase) && origin.UserInfo.Length == 0 && origin.AbsolutePath == "/"
            && origin.Query.Length == 0 && origin.Fragment.Length == 0 && request.Host.HasValue
            && string.Equals(origin.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
            && origin.Port == (request.Host.Port ?? (request.IsHttps ? 443 : 80));
    }

    #endregion

    #region Private Methods

    #endregion
}
