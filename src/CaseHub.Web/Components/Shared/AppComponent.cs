using CaseHub.Domain;
using CaseHub.Infrastructure.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;

namespace CaseHub.Web.Components.Shared;

/// <summary>
/// Base for pages and panels: makes sure the user is loaded, reloads data when the
/// location changes, and turns business-rule errors into a message instead of a crash.
/// </summary>
public abstract class AppComponent : ComponentBase, IDisposable
{
    [Inject] protected CurrentUser Me { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;

    protected string? Error { get; set; }
    protected string? Success { get; set; }
    protected bool Busy { get; set; }
    protected bool Loaded { get; private set; }

    /// <summary>Panels with complex parameters set this to false and load once.</summary>
    protected virtual bool ReloadOnParametersSet => true;

    protected virtual Task LoadAsync() => Task.CompletedTask;

    protected override async Task OnInitializedAsync()
    {
        await Me.EnsureInitializedAsync();
        Me.LocationChanged += OnLocationChanged;
        if (!ReloadOnParametersSet) await ReloadAsync();
    }

    protected override async Task OnParametersSetAsync()
    {
        if (ReloadOnParametersSet) await ReloadAsync();
    }

    protected async Task ReloadAsync()
    {
        if (!Me.IsRegistered) return;
        await Run(LoadAsync);
        Loaded = true;
    }

    /// <summary>Runs an action, showing rule violations as an error message.</summary>
    protected async Task<bool> Run(Func<Task> action, string? success = null)
    {
        Error = null;
        Success = null;
        Busy = true;
        try
        {
            await action();
            Success = success;
            return true;
        }
        catch (DomainException e) { Error = e.Message; }
        catch (AccessDeniedException e) { Error = e.Message; }
        catch (NotFoundException e) { Error = e.Message; }
        catch (DbUpdateConcurrencyException) { Error = "Someone else changed this record. Refresh and try again."; }
        catch (DbUpdateException e) when (e.InnerException?.Message.Contains("Check constraint") == true)
        {
            Error = "That change breaks a data rule: " + e.InnerException.Message;
        }
        finally { Busy = false; }
        return false;
    }

    /// <summary>Runs an action and reloads the component's data if it succeeded.</summary>
    protected async Task RunAndReload(Func<Task> action, string? success = null)
    {
        if (await Run(action, success))
        {
            var msg = Success;
            await Run(LoadAsync);
            Success = msg;
        }
    }

    private void OnLocationChanged() => _ = InvokeAsync(async () =>
    {
        await ReloadAsync();
        StateHasChanged();
    });

    public virtual void Dispose()
    {
        Me.LocationChanged -= OnLocationChanged;
        GC.SuppressFinalize(this);
    }

    protected static string Date(DateTime? d) => d?.ToString("dd MMM yyyy") ?? "";
    protected static string DateTimeText(DateTime? d) => d?.ToString("dd MMM yyyy HH:mm") ?? "";
}
