using CaseHub.Infrastructure.Data;
using CaseHub.Infrastructure.Files;
using CaseHub.Infrastructure.Security;
using CaseHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CaseHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCaseHub(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString("CaseHub")
                 ?? throw new InvalidOperationException("Connection string 'CaseHub' is missing.");
        var serverVersion = new MySqlServerVersion(new Version(8, 0, 36));

        services.AddDbContextFactory<CaseHubDbContext>(o => o
            .UseMySql(cs, serverVersion)
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new UtcSessionInterceptor()));

        services.Configure<CaseHubIdentityOptions>(config.GetSection("Identity"));
        services.Configure<FileStoreOptions>(config.GetSection("FileStore"));

        services.AddScoped<CurrentUser>();
        services.AddScoped<AppDb>();
        services.AddSingleton<IFileStore, LocalFileStore>();

        services.AddScoped<DirectoryService>();
        services.AddScoped<CaseService>();
        services.AddScoped<ArrangementService>();
        services.AddScoped<RequirementService>();
        services.AddScoped<VolunteerService>();
        services.AddScoped<NoteService>();
        services.AddScoped<DocumentService>();
        services.AddScoped<ConfigurationService>();
        services.AddScoped<AdminService>();
        services.AddScoped<ReportService>();
        return services;
    }
}
