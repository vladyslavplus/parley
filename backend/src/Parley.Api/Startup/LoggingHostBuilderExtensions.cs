using System.Globalization;
using Parley.SharedKernel.Logging;
using Serilog;
using Serilog.Formatting.Display;

namespace Parley.Api.Startup;

public static class LoggingHostBuilderExtensions
{
    /// <summary>
    /// Configures the host logger for the API (Serilog). Removes the default logging providers,
    /// so each event is written once, by the masked Serilog console sink. Providers added later
    /// (OpenTelemetry) still receive events through writeToProviders.
    /// </summary>
    public static void ConfigureSerilog(this WebApplicationBuilder builder)
    {
        // The default console provider would print a second, unmasked copy of every event.
        builder.Logging.ClearProviders();

        // The console sink is configured here, not in appsettings, so its formatter can
        // mask personal data in the rendered exception chain (stack frames included).
        builder.Host.UseSerilog((hostContext, loggingConfiguration) => loggingConfiguration
            .ReadFrom.Configuration(hostContext.Configuration)
            .Enrich.With<PersonalDataScrubbingEnricher>()
            .Enrich.WithProperty("Service", ApiConstants.ServiceName)
            .WriteTo.Console(new PersonalDataScrubbingTextFormatter(
                new MessageTemplateTextFormatter(ApiConstants.ConsoleOutputTemplate, CultureInfo.InvariantCulture))),
            preserveStaticLogger: false, writeToProviders: true);
    }
}
