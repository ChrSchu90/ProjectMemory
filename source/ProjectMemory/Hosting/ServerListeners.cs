namespace ProjectMemory.Hosting;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using ProjectMemory.Configuration;
using System;
using System.Net;
using System.Text.RegularExpressions;

/// <summary>
/// Configures the dedicated HTTP listeners from the application-owned startup settings.
/// </summary>
internal static class ServerListeners
{
    #region Static Fields

    private static readonly Regex ListenerUrl = new(@"\Ahttp://(?<host>localhost|[0-9.]+|\[[0-9a-fA-F:.]+\]):[1-9][0-9]{0,4}/?\z", RegexOptions.CultureInvariant);

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Validates both configured URLs and exclusively selects the application-owned listener addresses.
    /// </summary>
    /// <param name="builder">The host builder before the server is built.</param>
    /// <param name="options">The immutable startup configuration snapshot.</param>
    internal static void Configure(WebApplicationBuilder builder, ProjectMemoryOptions options)
    {
        var mcp = Parse(options.McpUrl, nameof(options.McpUrl));
        var web = Parse(options.WebInterfaceUrl, nameof(options.WebInterfaceUrl));
        if (options.EnableWebInterface && mcp.Port == web.Port)
            throw Invalid("McpUrl and WebInterfaceUrl must use different ports when administration is enabled.");
        if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
            throw Invalid("Kestrel:Endpoints is not supported. Configure McpUrl and WebInterfaceUrl instead.");

        // Freeze Kestrel's configuration so reloading cannot introduce another listener.
        builder.WebHost.ConfigureKestrel((context, kestrel) => kestrel.Configure(context.Configuration.GetSection("Kestrel"), reloadOnChange: false));
        var mcpAddress = options.McpUrl.TrimEnd('/');
        builder.WebHost.UseUrls(options.EnableWebInterface ? [mcpAddress, options.WebInterfaceUrl.TrimEnd('/')] : [mcpAddress]);
    }

    #endregion

    #region Private Methods

    private static Uri Parse(string? value, string name)
    {
        if (value is null)
            throw InvalidUrl(name);
        var match = ListenerUrl.Match(value);
        if (!match.Success || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Port is < 1 or > 65535)
            throw InvalidUrl(name);

        // Kestrel treats arbitrary DNS names as wildcard bindings. Require an actual IP or localhost.
        var host = match.Groups["host"].Value;
        if (host != "localhost")
        {
            if (!IPAddress.TryParse(host.Trim('[', ']'), out var address))
                throw InvalidUrl(name);
            if (uri.HostNameType == UriHostNameType.IPv4 && host != address.ToString())
                throw InvalidUrl(name);
            if (uri.HostNameType is not (UriHostNameType.IPv4 or UriHostNameType.IPv6))
                throw InvalidUrl(name);
        }

        return uri;
    }

    private static OptionsValidationException InvalidUrl(string name)
    {
        return Invalid($"{name} must be a single HTTP URL with an IP address or localhost, an explicit port between 1 and 65535, and no path other than /.");
    }

    private static OptionsValidationException Invalid(string message)
    {
        return new OptionsValidationException(Options.DefaultName, typeof(ProjectMemoryOptions), [message]);
    }

    #endregion
}
