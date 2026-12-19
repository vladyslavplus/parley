using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parley.Campaigns.Contracts.Events;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Contracts.Dashboard;
using Parley.Crm.Contracts.DemoSeed;
using Parley.Crm.Contracts.Metrics;
using Parley.Crm.Contracts.Outcomes;
using Parley.Crm.Contracts.Priority;
using Parley.Crm.Contracts.Recipients;
using Parley.Crm.Exports;
using Parley.Crm.Features.Activities.Consumers;
using Parley.Crm.Features.Contacts.Create;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Features.Pipelines.Consumers;
using Parley.Crm.Imports;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Crm.Readers;
using Parley.Crm.Seeding.DemoSeed;
using Parley.Crm.Shared.Owners;
using Parley.Crm.Shared.Pipelines;
using Parley.Crm.Tasks;
using Parley.Identity.Contracts.Events;
using Parley.SharedKernel.Idempotency.Persistence;
using Parley.SharedKernel.Outbox.Dispatching;
using Parley.SharedKernel.Persistence.Interceptors;

namespace Parley.Crm;

/// <summary>
/// CRM module boundary and registration: contacts, companies, tags, custom field
/// definitions and the crm schema. Identity (scope and permissions), the mediator pipeline,
/// tenancy and the data source are registered by the host.
/// </summary>
public static class Module
{
    /// <summary>
    /// Registers the CRM module. The migrations
    /// hosted service is registered before the outbox dispatcher, which reads the crm schema
    /// as soon as it starts.
    /// </summary>
    public static IServiceCollection AddCrm(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CrmExportOptions>()
            .Bind(configuration.GetSection(CrmExportOptions.SectionName));
        services.AddOptions<CrmImportOptions>()
            .Bind(configuration.GetSection(CrmImportOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Directory), "CrmImports directory must not be blank.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.QueueName), "CrmImports queue name must not be blank.")
            .Validate(options => options.MaxCsvBytes > 0, "CrmImports maximum CSV size must be positive.")
            .Validate(options => options.MaxRows > 0, "CrmImports maximum row count must be positive.")
            .Validate(options => options.PreviewSampleRows > 0, "CrmImports preview sample row count must be positive.")
            .Validate(options => options.PreviewMaxErrors > 0, "CrmImports preview error count must be positive.")
            .Validate(options => options.BatchSize > 0, "CrmImports batch size must be positive.")
            .Validate(options => options.FileLifetime > TimeSpan.Zero, "CrmImports file lifetime must be positive.")
            .ValidateOnStart();
        services.AddOptions<CrmTaskOptions>()
            .Bind(configuration.GetSection(CrmTaskOptions.SectionName));
        services.AddOptions<CrmOrderOptions>()
            .Bind(configuration.GetSection(CrmOrderOptions.SectionName))
            .Validate(
                options => options.FutureTolerance >= TimeSpan.Zero && options.FutureTolerance <= CrmOrderOptions.MaximumFutureTolerance,
                "Crm:Orders future tolerance is out of range.")
            .ValidateOnStart();
        services.AddOptions<CrmOrderWebhookOptions>()
            .Bind(configuration.GetSection(CrmOrderWebhookOptions.SectionName))
            .Validate(
                options => options.ReplayWindow > TimeSpan.Zero && options.ReplayWindow <= CrmOrderWebhookOptions.MaximumReplayWindow,
                "Crm:OrderWebhook replay window is out of range.")
            .Validate(options => options.PermitLimit >= 1, "Crm:OrderWebhook permit limit must be positive.")
            .Validate(options => options.Window > TimeSpan.Zero, "Crm:OrderWebhook window must be positive.")
            .ValidateOnStart();
        services.AddSingleton<ContactExportStorage>();
        services.AddScoped<ContactExportScheduler>();
        services.AddSingleton<CrmImportStorage>();
        services.AddScoped<CrmImportScheduler>();
        services.AddScoped<CrmImportPlanBuilder>();
        services.AddScoped<CrmImportPreviewService>();
        services.AddScoped<CrmImportStarter>();
        services.AddScoped<CrmImportJob>();
        services.AddScoped<CrmImportCleanupJob>();
        services.AddScoped<OwnerDirectory>();
        services.AddScoped<ICrmCustomerMetricsReader, CrmCustomerMetricsReader>();
        services.AddScoped<ICrmPriorityFactsReader, CrmPriorityFactsReader>();
        services.AddScoped<ICrmDashboardReader, CrmDashboardReader>();
        services.AddScoped<ICrmAudienceReader, CrmAudienceReader>();
        services.AddScoped<ICrmContactExistenceChecker, CrmContactExistenceChecker>();
        services.AddScoped<ICrmAudienceMetadataReader, CrmAudienceMetadataReader>();
        services.AddScoped<ICrmRecipientProfileReader, CrmRecipientProfileReader>();
        services.AddScoped<ICrmContactEmailLookup, CrmContactEmailLookup>();
        services.AddScoped<ICrmOutcomeReader, CrmOutcomeReader>();
        services.AddScoped<ICrmDemoSeeder, CrmDemoSeeder>();
        services.AddScoped<ICrmDemoSimulatedOrderWriter, CrmDemoSimulatedOrderWriter>();
        services.AddIdempotencyStore<CrmDbContext>();

        services.AddDbContext<CrmDbContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(provider.GetRequiredService<AuditStampingInterceptor>()));

        services.AddHostedService<CrmMigrationsHostedService>();
        services.AddScoped<DefaultPipelineProvisioner>();
        services.AddScoped<TaskDueSoonJob>();
        services.AddScoped<TaskDueSoonScanJob>();
        services.AddOutbox<CrmDbContext>(configuration);
        services.AddIntegrationEventConsumer<OrganizationCreated, CrmDbContext, OrganizationCreatedConsumer>();
        services.AddIntegrationEventConsumer<CampaignEmailSent, CrmDbContext, CampaignEmailSentConsumer>();
        services.AddIntegrationEventConsumer<RecipientUnsubscribed, CrmDbContext, RecipientUnsubscribedConsumer>();

        services.AddValidatorsFromAssemblyContaining<CreateContactCommandValidator>();

        return services;
    }
}
