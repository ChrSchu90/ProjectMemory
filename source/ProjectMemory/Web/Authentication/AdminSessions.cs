namespace ProjectMemory.Web.Authentication;

using Microsoft.Extensions.Options;
using ProjectMemory.Configuration;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System;

/// <summary>
/// Owns bounded, process-local administrator sessions and the password attempt budget.
/// </summary>
internal sealed class AdminSessions
{
    #region Static Fields

    internal const string Scheme = "ProjectMemoryAdmin";
    private const string SessionClaim = "projectmemory:admin-session";
    private const int MaximumSessions = 32;
    private const int MaximumFailures = 5;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(1);

    #endregion

    #region Private Fields

    private readonly Lock _sync = new();
    private readonly TimeProvider _clock;
    private readonly byte[] _passwordHash;
    private readonly Dictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _failures = new();

    #endregion

    #region Constructors

    /// <summary>
    /// Captures only a fixed-size password digest for comparisons.
    /// </summary>
    /// <param name="options">Validated server configuration.</param>
    /// <param name="clock">Clock used for expiration and throttling.</param>
    public AdminSessions(IOptions<ProjectMemoryOptions> options, TimeProvider clock)
    {
        _clock = clock;
        var password = options.Value.AdminPassword;
        if (!ValidPassword(password))
            throw new InvalidOperationException("A valid administration password is required.");
        _passwordHash = SHA256.HashData(Encoding.UTF8.GetBytes(password!));
    }

    #endregion

    #region Properties

    #endregion

    #region Public Methods

    /// <summary>
    /// Validates the configured password without modifying it.
    /// </summary>
    /// <param name="password">The server-only password.</param>
    /// <returns>Whether it meets the length and character rules.</returns>
    internal static bool ValidPassword(string? password)
    {
        return password is { Length: >= 4 and <= 256 } && !string.IsNullOrWhiteSpace(password) && !password.Any(char.IsControl);
    }

    /// <summary>
    /// Checks a password and creates an expiring, revocable session if admitted.
    /// </summary>
    /// <param name="password">The submitted password.</param>
    /// <returns>A principal and expiry on success, or a throttling indicator or failed attempt.</returns>
    internal (ClaimsPrincipal? Principal, DateTimeOffset Expires, bool Throttled) SignIn(string password)
    {
        lock (_sync)
        {
            var now = _clock.GetUtcNow();
            while (_failures.TryPeek(out var failed) && now - failed >= FailureWindow)
            {
                _failures.Dequeue();
            }

            if (_failures.Count >= MaximumFailures)
                return (null, default, true);
            if (!ValidPassword(password) || !CryptographicOperations.FixedTimeEquals(_passwordHash, SHA256.HashData(Encoding.UTF8.GetBytes(password))))
            {
                _failures.Enqueue(now);
                return (null, default, false);
            }

            foreach (var expired in _sessions.Where(item => item.Value <= now).Select(item => item.Key).ToArray())
            {
                _sessions.Remove(expired);
            }

            if (_sessions.Count >= MaximumSessions)
                return (null, default, true);
            var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var expires = now + Lifetime;
            _sessions.Add(id, expires);
            return (new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "Administrator"), new Claim(SessionClaim, id)], Scheme)), expires, false);
        }
    }

    /// <summary>
    /// Revalidates the server-owned session rather than trusting a circuit's cached identity.
    /// </summary>
    /// <param name="principal">The protected cookie or server-side circuit principal.</param>
    /// <returns>Whether the session is currently active.</returns>
    internal bool IsValid(ClaimsPrincipal principal)
    {
        var id = principal.FindFirst(SessionClaim)?.Value;
        lock (_sync)
        {
            return principal.Identity?.IsAuthenticated == true && id is not null && _sessions.TryGetValue(id, out var expires) && expires > _clock.GetUtcNow();
        }
    }

    /// <summary>
    /// Revokes a session for every tab and circuit using it.
    /// </summary>
    /// <param name="principal">The session principal to revoke.</param>
    internal void Revoke(ClaimsPrincipal principal)
    {
        var id = principal.FindFirst(SessionClaim)?.Value;
        if (id is null)
            return;
        lock (_sync)
        {
            _sessions.Remove(id);
        }
    }

    #endregion

    #region Private Methods

    #endregion
}
