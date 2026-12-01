namespace ProjectMemory.Web.Authentication;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.Extensions.Logging;
using System.Threading.Tasks;
using System.Threading;
using System;

/// <summary>
/// Updates an interactive circuit when its server-owned administrator session expires or is revoked.
/// </summary>
/// <param name="loggerFactory">Framework authentication logger factory.</param>
/// <param name="sessions">The authoritative session registry.</param>
internal sealed class AdminAuthenticationStateProvider(ILoggerFactory loggerFactory, AdminSessions sessions) : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    #region Static Fields

    #endregion

    #region Private Fields

    #endregion

    #region Constructors

    #endregion

    #region Properties

    /// <inheritdoc />
    protected override TimeSpan RevalidationInterval => TimeSpan.FromSeconds(15);

    #endregion

    #region Public Methods

    /// <inheritdoc />
    protected override Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        return Task.FromResult(!cancellationToken.IsCancellationRequested && sessions.IsValid(authenticationState.User));
    }

    #endregion

    #region Private Methods

    #endregion
}
