namespace ProjectMemory.Web.Authentication;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using ProjectMemory.Web.Components;
using System;
using System.IO;
using System.Threading.Tasks;

/// <summary>
/// Handles authentication on ordinary HTTP requests, not inside a Blazor circuit.
/// </summary>
internal static class AdminLoginEndpoints
{
    #region Static Fields

    private const int MaximumFormBytes = 8192;

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Registers the private login and logout form endpoints.
    /// </summary>
    /// <param name="app">The administration-enabled host.</param>
    internal static void Map(WebApplication app)
    {
        app.MapGet("/login", (HttpContext context, IAntiforgery antiforgery, AdminSessions sessions) => sessions.IsValid(context.User)
            ? Results.Redirect("/") : LoginPage(context, antiforgery)).AllowAnonymous();
        app.MapPost("/login", SignInAsync).AllowAnonymous();
        app.MapPost("/logout", SignOutAsync);
    }

    #endregion

    #region Private Methods

    private static IResult LoginPage(HttpContext context, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        return new RazorComponentResult<Login>(new
        {
            AntiforgeryFieldName = tokens.FormFieldName,
            AntiforgeryToken = tokens.RequestToken!,
            SignInFailed = context.Request.Query.ContainsKey("failed"),
            IsHttps = context.Request.IsHttps
        }) { PreventStreamingRendering = true };
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IAntiforgery antiforgery, AdminSessions sessions)
    {
        if (!await ValidFormAsync(context, antiforgery).ConfigureAwait(false))
            return Results.BadRequest();
        var form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
        if (form["password"].Count != 1)
            return Results.BadRequest();
        var login = sessions.SignIn(form["password"].ToString());
        if (login.Throttled)
        {
            context.Response.Headers.RetryAfter = "60";
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (login.Principal is null)
            return Results.Redirect("/login?failed=1");
        // Replace a previous cookie session, including its open circuits.
        sessions.Revoke(context.User);
        await context.SignInAsync(AdminSessions.Scheme, login.Principal, new AuthenticationProperties { ExpiresUtc = login.Expires, IsPersistent = false, AllowRefresh = false }).ConfigureAwait(false);
        return Results.Redirect("/");
    }

    private static async Task<IResult> SignOutAsync(HttpContext context, IAntiforgery antiforgery, AdminSessions sessions)
    {
        if (!await ValidFormAsync(context, antiforgery).ConfigureAwait(false))
            return Results.BadRequest();
        sessions.Revoke(context.User);
        await context.SignOutAsync(AdminSessions.Scheme).ConfigureAwait(false);
        return Results.Redirect("/login");
    }

    private static async Task<bool> ValidFormAsync(HttpContext context, IAntiforgery antiforgery)
    {
        if (!context.Request.HasFormContentType || context.Request.ContentLength > MaximumFormBytes)
            return false;
        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
        {
            limit.MaxRequestBodySize = MaximumFormBytes;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is AntiforgeryValidationException or InvalidDataException or BadHttpRequestException)
        {
            return false;
        }
    }

    #endregion
}
