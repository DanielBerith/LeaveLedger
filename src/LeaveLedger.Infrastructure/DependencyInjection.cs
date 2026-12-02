using LeaveLedger.Application.Abstractions;
using LeaveLedger.Infrastructure.Events;
using LeaveLedger.Infrastructure.Jobs;
using LeaveLedger.Infrastructure.Persistence;
using LeaveLedger.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LeaveLedger.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "LeaveLedger";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.Configure<AccrualJobOptions>(configuration.GetSection(AccrualJobOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        services.AddSingleton<MonthlyAccrualJob>();
        services.AddHostedService(provider => provider.GetRequiredService<MonthlyAccrualJob>());
        return services;
    }
}
