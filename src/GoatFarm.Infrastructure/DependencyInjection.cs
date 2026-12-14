using GoatFarm.Application.Assistant;
using GoatFarm.Application.Interfaces;
using GoatFarm.Domain.Common;
using GoatFarm.Infrastructure.Configuration;
using GoatFarm.Infrastructure.Services.Hosted;
using GoatFarm.Infrastructure.Diagnostics;
using GoatFarm.Infrastructure.Persistence;
using GoatFarm.Infrastructure.Repositories;
using GoatFarm.Infrastructure.Services;
using GoatFarm.Infrastructure.Services.Assistant;
using GoatFarm.Infrastructure.Services.Assistant.Tools;
using GoatFarm.Infrastructure.Services.Extended;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoatFarm.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = ConnectionStringResolver.Resolve(configuration);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is missing or empty. " +
                "Set ONE of these, then redeploy:\n" +
                "  • Railway: link Postgres and set ConnectionStrings__DefaultConnection=${{Postgres.DATABASE_URL}}\n" +
                "  • Railway: or rely on DATABASE_URL when Postgres is in the same project\n" +
                "  • Azure: ConnectionStrings__DefaultConnection (two underscores)\n" +
                "  • Local: appsettings.Development.json");
        }

        services.AddMemoryCache();

        services.AddSingleton<QueryMetricsInterceptor>();
        services.AddDbContext<GoatFarmDbContext>((sp, options) =>
            options.UseNpgsql(connectionString, npgsql =>
            {
                npgsql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorCodesToAdd: null);
                npgsql.CommandTimeout(60);
            }).AddInterceptors(sp.GetRequiredService<QueryMetricsInterceptor>()));

        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<IGoatService, GoatService>();
        services.AddScoped<IBreedingService, BreedingService>();
        services.AddScoped<ISearchService, SearchService>();
        services.AddScoped<IFeedService, FeedService>();
        services.AddScoped<IMilkService, MilkService>();
        services.AddScoped<ICashMovementService, CashMovementService>();
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddScoped<FinanceMonthLockService>();
        services.AddScoped<IFarmCsvExportService, FarmCsvExportService>();
        services.AddScoped<IVaccineService, VaccineService>();
        services.AddScoped<IReminderService, ReminderService>();
        services.AddScoped<IStatisticsService, StatisticsService>();
        services.AddScoped<IFarmMetricsService, FarmMetricsService>();
        services.Configure<BackupOptions>(configuration.GetSection(BackupOptions.SectionName));
        services.AddSingleton(_ => S3OffsiteBackupStore.FromConfiguration(configuration));
        services.AddScoped<IBackupService, BackupService>();
        services.AddHostedService<ScheduledBackupHostedService>();
        services.AddScoped<IReportsService, ReportsService>();
        services.AddScoped<IUserSettingsService, UserSettingsService>();
        services.AddScoped<ILookupService, LookupService>();
        services.AddScoped<IDoubleEntryGuardService, DoubleEntryGuardService>();
        services.AddScoped<DuplicateMoneyCheck>();
        services.AddScoped<ITaskService, TaskService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IApprovalService, ApprovalService>();
        services.AddScoped<ITradingService, TradingService>();
        services.AddScoped<IProjectsService, ProjectsService>();
        services.AddScoped<ILedgerService, LedgerService>();
        services.AddScoped<IProductsService, ProductsService>();
        services.AddScoped<ITreatmentService, TreatmentService>();
        services.AddScoped<IApprovalExecutionService, ApprovalExecutionService>();

        services.AddSingleton(OpenAiOptions.FromConfiguration(configuration));
        services.AddSingleton<ILlmClient, OpenAiLlmClient>();
        services.AddSingleton<AssistantConversationStore>();
        services.AddScoped<IAssistantTool, GetMilkSummaryTool>();
        services.AddScoped<IAssistantTool, GetMilkRecordsTool>();
        services.AddScoped<IAssistantTool, GetFinanceSummaryTool>();
        services.AddScoped<IAssistantTool, GetExpensesTool>();
        services.AddScoped<IAssistantTool, GetReportsTool>();
        services.AddScoped<IAssistantTool, GetDashboardTool>();
        services.AddScoped<IAssistantTool, ResolveNavigationTool>();
        services.AddScoped<IAssistantService, AssistantService>();

        return services;
    }
}
