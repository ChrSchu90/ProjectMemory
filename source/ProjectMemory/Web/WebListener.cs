namespace ProjectMemory.Web;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using ProjectMemory.Configuration;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System;

/// <summary>
/// Preserves the configured transport listeners and adds a distinct private web listener only on opt-in.
/// </summary>
internal static class WebListener
{
    #region Static Fields

    private const string EndpointName = "ProjectMemoryAdministration";

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Configures an additional administration listener without changing MCP listener selection.
    /// </summary>
    /// <param name="builder">The host builder after default MCP URL selection.</param>
    /// <param name="options">The startup configuration snapshot.</param>
    internal static void Configure(WebApplicationBuilder builder, ProjectMemoryOptions options)
    {
        if (!options.EnableWebInterface)
            return;
        if (options.WebInterfacePort is < 1 or > 65535)
            throw Invalid("WebInterfacePort must be between 1 and 65535.");
        var container = builder.Configuration["DOTNET_RUNNING_IN_CONTAINER"];
        var address = string.Equals(container, "true", StringComparison.OrdinalIgnoreCase) || container == "1" ? "0.0.0.0" : "127.0.0.1";
        var webUrl = $"http://{address}:{options.WebInterfacePort.ToString(CultureInfo.InvariantCulture)}";
        var endpoints = builder.Configuration.GetSection("Kestrel:Endpoints");
        if (endpoints.Exists())
        {
            if (endpoints.GetSection(EndpointName).Exists() || builder.Configuration.GetValue<bool>(WebHostDefaults.PreferHostingUrlsKey))
                throw Invalid("The administration endpoint name is reserved and PreferHostingUrls cannot override configured Kestrel endpoints when administration is enabled.");
            CheckPorts(endpoints.GetChildren().Select(endpoint => endpoint["Url"] ?? string.Empty), options.WebInterfacePort);
            builder.Configuration[$"Kestrel:Endpoints:{EndpointName}:Url"] = webUrl;
            // The local-port security classification must not change while the process is running.
            builder.WebHost.ConfigureKestrel((context, kestrel) => kestrel.Configure(context.Configuration.GetSection("Kestrel"), reloadOnChange: false));
            return;
        }

        var urls = builder.Configuration[WebHostDefaults.ServerUrlsKey];
        var existing = !string.IsNullOrWhiteSpace(urls) ? Split(urls) : ExpandPortConfiguration(builder.Configuration);
        if (existing.Length == 0)
            throw Invalid("Administration requires at least one MCP listener address.");
        CheckPorts(existing, options.WebInterfacePort);
        builder.WebHost.ConfigureKestrel((context, kestrel) => kestrel.Configure(context.Configuration.GetSection("Kestrel"), reloadOnChange: false));
        builder.WebHost.UseUrls(existing.Append(webUrl).ToArray());
    }

    #endregion

    #region Private Methods

    private static string[] Split(string? value)
    {
        return (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string[] ExpandPortConfiguration(IConfiguration configuration)
    {
        return Split(configuration[WebHostDefaults.HttpPortsKey]).Select(port => $"http://*:{port}")
            .Concat(Split(configuration[WebHostDefaults.HttpsPortsKey]).Select(port => $"https://*:{port}")).ToArray();
    }

    private static void CheckPorts(IEnumerable<string> urls, int webPort)
    {
        foreach (var url in urls)
        {
            var normalized = url.Replace("://*", "://localhost", StringComparison.Ordinal).Replace("://+", "://localhost", StringComparison.Ordinal);
            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Port < 0)
                throw Invalid("Administration requires explicit HTTP or HTTPS MCP listener addresses.");
            if (uri.Port == webPort)
                throw Invalid("WebInterfacePort collides with an MCP listener.");
        }
    }

    private static OptionsValidationException Invalid(string message)
    {
        return new OptionsValidationException(Options.DefaultName, typeof(ProjectMemoryOptions), [message]);
    }

    #endregion
}
