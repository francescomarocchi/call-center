using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using System.Text.Encodings.Web;

namespace CallCenter.Core.Features.Auth.Infrastructure;

public interface ICurrentUser
{
    string Sub { get; }
    string? Name { get; }
    string? Email { get; }
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public string Sub =>
        Principal?.FindFirstValue("sub")
        ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated user has no sub claim.");

    public string? Name =>
        Principal?.FindFirstValue("name")
        ?? Principal?.FindFirstValue(ClaimTypes.Name)
        ?? Principal?.Identity?.Name;

    public string? Email => Principal?.FindFirstValue("email");
}

/// <summary>
/// Local-development identity. Enabled with Auth:Mode=Dev so the stack runs without Cognito.
/// The X-Dev-User header can impersonate a different subject.
/// </summary>
public sealed class DevAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Dev";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var sub = Request.Headers["X-Dev-User"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(sub))
        {
            sub = Request.Query["devUser"].FirstOrDefault();
        }

        if (string.IsNullOrWhiteSpace(sub))
        {
            sub = configuration["Auth:DevUser:Sub"] ?? "dev-operator";
        }

        var defaultSub = configuration["Auth:DevUser:Sub"] ?? "dev-operator";
        var configuredName = configuration["Auth:DevUser:DisplayName"] ?? "Dev Operator";
        var humanized = string.Join(' ', sub.Split(['.', '-', '_'], StringSplitOptions.RemoveEmptyEntries));
        var name = string.Equals(sub, defaultSub, StringComparison.OrdinalIgnoreCase)
            ? configuredName
            : (humanized.Length == 0 ? "Dev Operator" : char.ToUpperInvariant(humanized[0]) + humanized[1..]);

        var email = configuration["Auth:DevUser:Email"] ?? "dev@example.com";

        var claims = new[]
        {
            new Claim("sub", sub),
            new Claim(ClaimTypes.NameIdentifier, sub),
            new Claim("name", name),
            new Claim(ClaimTypes.Name, name),
            new Claim("email", email)
        };

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
