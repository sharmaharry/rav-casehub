using CaseHub.Domain;
using CaseHub.Infrastructure;
using CaseHub.Infrastructure.Security;
using CaseHub.Infrastructure.Services;
using CaseHub.Web.Auth;
using CaseHub.Web.Components;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCaseHub(builder.Configuration);
builder.Services.AddCaseHubAuthentication(builder.Configuration, builder.Environment);
builder.Services.AddAuthorization(o =>
    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

// Fingerprinted, compressed static files (.NET 9+). Allowed anonymously so CSS/JS load on the sign-in redirect.
app.MapStaticAssets().AllowAnonymous();

// Document download (checks documents.view at the document's own location).
app.MapGet("/documents/{id:guid}", async (Guid id, DocumentService documents) =>
{
    try
    {
        var (doc, stream) = await documents.OpenAsync(id);
        return Results.File(stream, doc.ContentType, doc.FileName);
    }
    catch (AccessDeniedException) { return Results.Forbid(); }
    catch (NotFoundException) { return Results.NotFound(); }
});

// CSV export of open cases for the chosen location.
app.MapGet("/reports/open-cases.csv", async (Guid location, CurrentUser user, ReportService reports) =>
{
    try
    {
        await user.EnsureInitializedAsync();
        user.SwitchLocation(location);
        var csv = await reports.OpenCasesCsvAsync();
        return Results.File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"open-cases-{DateTime.UtcNow:yyyyMMdd}.csv");
    }
    catch (AccessDeniedException) { return Results.Forbid(); }
});

app.MapGet("/account/signout", async (HttpContext ctx, IConfiguration config) =>
{
    if (string.Equals(config["Authentication:Mode"], "Development", StringComparison.OrdinalIgnoreCase))
        return Results.Redirect("/");
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = "/" });
    return Results.Empty;
});

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
