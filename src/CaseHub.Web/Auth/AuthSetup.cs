using System.Security.Claims;
using System.Text.Encodings.Web;
using CaseHub.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Options;

namespace CaseHub.Web.Auth;

/// <summary>
/// Pluggable sign-in. Authentication:Mode is either
///   "Oidc"        - any OpenID Connect provider (Entra ID, Auth0, Okta, Keycloak, Google...)
///   "Development" - signs everyone in as a fixed user; refused outside the Development environment.
/// CaseHub only needs a stable subject claim; e-mail and name are used when present.
/// </summary>
public static class AuthSetup
{
    public static IServiceCollection AddCaseHubAuthentication(this IServiceCollection services, IConfiguration config, IHostEnvironment env)
    {
        var mode = config["Authentication:Mode"] ?? "Oidc";

        if (string.Equals(mode, "Development", StringComparison.OrdinalIgnoreCase))
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException("Authentication:Mode=Development is only allowed in the Development environment.");
            services.AddAuthentication(DevAuthenticationHandler.SchemeName)
                .AddScheme<DevAuthOptions, DevAuthenticationHandler>(DevAuthenticationHandler.SchemeName,
                    o => config.GetSection("Authentication:Development").Bind(o));
        }
        else
        {
            var oidc = config.GetSection("Authentication:Oidc");
            services.AddAuthentication(o =>
                {
                    o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                })
                .AddCookie(o =>
                {
                    o.Cookie.Name = "casehub.auth";
                    o.Cookie.HttpOnly = true;
                    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    o.Cookie.SameSite = SameSiteMode.Lax;
                    o.ExpireTimeSpan = TimeSpan.FromHours(8);
                    o.SlidingExpiration = true;
                })
                .AddOpenIdConnect(o =>
                {
                    o.Authority = oidc["Authority"];
                    o.ClientId = oidc["ClientId"];
                    o.ClientSecret = oidc["ClientSecret"];
                    o.ResponseType = "code";
                    o.UsePkce = true;
                    o.SaveTokens = false;
                    o.MapInboundClaims = false; // keep raw claim names: sub, oid, email, name
                    o.GetClaimsFromUserInfoEndpoint = oidc.GetValue("GetClaimsFromUserInfoEndpoint", true);
                    o.CallbackPath = oidc["CallbackPath"] ?? "/signin-oidc";
                    o.SignedOutCallbackPath = oidc["SignedOutCallbackPath"] ?? "/signout-callback-oidc";
                    o.Scope.Clear();
                    foreach (var scope in (oidc["Scopes"] ?? "openid profile email").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        o.Scope.Add(scope);
                    o.TokenValidationParameters.NameClaimType = config["Identity:NameClaimType"] ?? "name";
                });
        }

        services.AddHttpContextAccessor();
        services.AddCascadingAuthenticationState();
        services.AddScoped<IPrincipalAccessor, PrincipalAccessor>();
        return services;
    }
}

public class DevAuthOptions : AuthenticationSchemeOptions
{
    public string Subject { get; set; } = "dev-admin";
    public string Email { get; set; } = "admin@example.org";
    public string Name { get; set; } = "Dev Admin";
}

/// <summary>Signs every request in as the configured development user. Never enabled outside Development.</summary>
public class DevAuthenticationHandler(IOptionsMonitor<DevAuthOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<DevAuthOptions>(options, logger, encoder)
{
    public const string SchemeName = "Development";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity(
        [
            new Claim("sub", Options.Subject),
            new Claim("email", Options.Email),
            new Claim("name", Options.Name)
        ], SchemeName, "name", ClaimTypes.Role);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

/// <summary>Gets the user from the Blazor circuit, or from the HTTP request for minimal-API endpoints.</summary>
public class PrincipalAccessor(AuthenticationStateProvider authState, IHttpContextAccessor http) : IPrincipalAccessor
{
    public async Task<ClaimsPrincipal> GetPrincipalAsync()
    {
        try
        {
            return (await authState.GetAuthenticationStateAsync()).User;
        }
        catch (InvalidOperationException)
        {
            return http.HttpContext?.User ?? new ClaimsPrincipal(new ClaimsIdentity());
        }
    }
}
