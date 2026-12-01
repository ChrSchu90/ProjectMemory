namespace ProjectMemory.Web;

using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor.Services;
using ProjectMemory.Configuration;
using ProjectMemory.Web.Authentication;
using ProjectMemory.Web.Components;
using ProjectMemory.Web.Services;
using System.Net;
using System.Threading.Tasks;
using System;

/// <summary>
/// Registers and maps the opt-in administration module without exposing it on the MCP listener.
/// </summary>
internal static class WebAdministrationHost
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
    /// Registers the UI, protected session authentication and circuit-scoped adapter.
    /// </summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="configuration">The trusted proxy configuration.</param>
    internal static void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        if (configuration.GetValue<bool>("FORWARDEDHEADERS_ENABLED") || configuration.GetValue<bool>("ASPNETCORE_FORWARDEDHEADERS_ENABLED"))
            throw new OptionsValidationException("ForwardedHeaders", typeof(ForwardedHeadersOptions), ["Unrestricted automatic forwarded headers are incompatible with the administration listener. Configure exact KnownProxies instead."]);
        services.AddSingleton(TimeProvider.System);
        // Only explicit proxies may assert that the browser connection used TLS.
        var forwarding = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
        foreach (var proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").GetChildren())
        {
            if (!IPAddress.TryParse(proxy.Value, out var address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
                throw new OptionsValidationException("ForwardedHeaders", typeof(ForwardedHeadersOptions), ["KnownProxies must contain exact trusted IP addresses."]);
            forwarding.KnownProxies.Add(address);
        }

        services.AddSingleton(forwarding);
        services.AddSingleton<AdminSessions>();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        
        // The framework also initializes its XML key ring independently of the ephemeral provider.
        services.AddSingleton<InMemoryXmlRepository>();
        services.AddOptions<KeyManagementOptions>().Configure<InMemoryXmlRepository>((options, repository) =>
        {
            options.XmlRepository = repository;
            options.XmlEncryptor = new NullXmlEncryptor();
        });
        
        // The trusted proxy's effective request scheme determines whether cookies are Secure.
        services.AddAuthentication(AdminSessions.Scheme).AddCookie(AdminSessions.Scheme, options =>
        {
            options.Cookie.Name = "ProjectMemoryAdmin";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.LoginPath = "/login";
            options.SlidingExpiration = false;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = context =>
                {
                    var requestServices = context.HttpContext.RequestServices;
                    var port = new Uri(requestServices.GetRequiredService<IOptions<ProjectMemoryOptions>>().Value.WebInterfaceUrl).Port;
                    if (context.HttpContext.Connection.LocalPort != port || !requestServices.GetRequiredService<AdminSessions>().IsValid(context.Principal!))
                    {
                        context.RejectPrincipal();
                    }

                    return Task.CompletedTask;
                }
            };
        });
        services.AddAuthorization();
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "ProjectMemoryCsrf";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, AdminAuthenticationStateProvider>();
        services.AddScoped<WebAdminService>();
        services.AddSingleton<WebDownloadEndpoints>();
        services.AddMudServices();
    }

    /// <summary>
    /// Maps the administration endpoints and applies the listener and authentication boundary.
    /// </summary>
    /// <param name="app">The built host.</param>
    /// <param name="options">Validated startup options.</param>
    internal static void Map(WebApplication app, ProjectMemoryOptions options)
    {
        var webPort = new Uri(options.WebInterfaceUrl).Port;
        // Never apply administration-specific forwarding rules to MCP requests.
        app.UseWhen(context => context.Connection.LocalPort == webPort,
            branch => branch.UseForwardedHeaders(app.Services.GetRequiredService<ForwardedHeadersOptions>()));
        app.Use(async (context, next) =>
        {
            var web = context.Connection.LocalPort == webPort;
            if (!WebRequestBoundary.IsAllowed(context.Connection.LocalPort, webPort, context.Request.Path))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (web)
            {
                context.Response.OnStarting(() =>
                {
                    WebRequestBoundary.ApplyResponseHeaders(context.Response);
                    return Task.CompletedTask;
                });
                if (!WebRequestBoundary.IsAllowedBrowserRequest(context.Request))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }

            await next(context);
        });
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            if (context.Connection.LocalPort == webPort && !WebRequestBoundary.IsAnonymousRequest(context.Request)
                && !context.RequestServices.GetRequiredService<AdminSessions>().IsValid(context.User))
            {
                if (HttpMethods.IsGet(context.Request.Method) && context.Request.Path == "/")
                {
                    context.Response.Redirect("/login");
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                }

                return;
            }

            await next(context);
        });
        app.UseAuthorization();
        app.UseAntiforgery();
        AdminLoginEndpoints.Map(app);
        WebDownloadEndpoints.Map(app);
        app.MapStaticAssets();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode(settings => settings.DisableWebSocketCompression = true).RequireAuthorization();
    }

    #endregion

    #region Private Methods

    #endregion
}
