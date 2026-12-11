using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Parley.Api.Startup;
using Xunit;

namespace Parley.UnitTests.Startup;

/// <summary>Startup checks of the host logger: the default console provider is removed, later providers are kept.</summary>
public sealed class LoggingHostBuilderExtensionsTests
{
    [Fact]
    public void ConfigureSerilog_RemovesDefaultConsoleProviderAndKeepsProvidersAddedAfterwards()
    {
        var builder = WebApplication.CreateBuilder();
        var laterProvider = NullLoggerProvider.Instance;

        builder.ConfigureSerilog();
        builder.Logging.AddProvider(laterProvider);

        builder.Services.Should().NotContain(descriptor =>
            descriptor.ServiceType == typeof(ILoggerProvider) && descriptor.ImplementationType == typeof(ConsoleLoggerProvider));
        builder.Services.Should().Contain(descriptor =>
            descriptor.ServiceType == typeof(ILoggerProvider) && ReferenceEquals(descriptor.ImplementationInstance, laterProvider));
    }
}
