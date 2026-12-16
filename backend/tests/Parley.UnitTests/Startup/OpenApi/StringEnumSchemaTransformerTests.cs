using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Parley.Api.Startup.OpenApi;
using Parley.Crm.Features.Contacts.Exports.Shared;
using Parley.Crm.Features.Contacts.Shared;
using Parley.Insights.Features.Priority.Shared;
using Parley.Insights.Features.Scores.Read;
using Xunit;

namespace Parley.UnitTests.Startup.OpenApi;

/// <summary>The schema transformer adds allowed string values without dropping the null flag of nullable properties.</summary>
public sealed class StringEnumSchemaTransformerTests
{
    private const string ClvSegmentProperty = "clvSegment";

    private const string StatusProperty = "status";

    [Theory]
    [InlineData(typeof(ContactView))]
    [InlineData(typeof(PriorityItemView))]
    [InlineData(typeof(ContactScoresView))]
    public async Task TransformAsync_NullableClvSegment_KeepsNullInTypeAndEnum(Type viewType)
    {
        var schema = CreateSchema(ClvSegmentProperty, JsonSchemaType.String | JsonSchemaType.Null);
        var context = CreateContext(viewType);

        await new StringEnumSchemaTransformer().TransformAsync(schema, context, CancellationToken.None);

        var transformed = (OpenApiSchema)schema.Properties![ClvSegmentProperty];
        transformed.Type.Should().Be(JsonSchemaType.String | JsonSchemaType.Null);
        transformed.Enum!.Any(node => node is null).Should().BeTrue();
        transformed.Enum!.Any(node => node?.GetValue<string>() == "high_value_active").Should().BeTrue();
    }

    [Fact]
    public async Task TransformAsync_NonNullableStringEnum_DropsNullInTypeAndEnum()
    {
        var schema = CreateSchema(StatusProperty, JsonSchemaType.String);
        var context = CreateContext(typeof(ContactExportView));

        await new StringEnumSchemaTransformer().TransformAsync(schema, context, CancellationToken.None);

        var transformed = (OpenApiSchema)schema.Properties![StatusProperty];
        transformed.Type.Should().Be(JsonSchemaType.String);
        transformed.Enum!.Any(node => node is null).Should().BeFalse();
        transformed.Enum!.Any(node => node?.GetValue<string>() == "completed").Should().BeTrue();
    }

    private static OpenApiSchema CreateSchema(string propertyName, JsonSchemaType type) => new()
    {
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            [propertyName] = new OpenApiSchema { Type = type },
        },
    };

    private static OpenApiSchemaTransformerContext CreateContext(Type type) => new()
    {
        DocumentName = "v1",
        ParameterDescription = null!,
        JsonPropertyInfo = null!,
        ApplicationServices = null!,
        JsonTypeInfo = JsonSerializerOptions.Default.GetTypeInfo(type)!,
    };
}
