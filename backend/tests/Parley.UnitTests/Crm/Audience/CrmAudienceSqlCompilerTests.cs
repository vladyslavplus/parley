using AwesomeAssertions;
using Npgsql;
using NpgsqlTypes;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Readers;
using Xunit;

namespace Parley.UnitTests.Crm.Audience;

/// <summary>
/// The SQL compiler binds every dynamic value as a typed parameter and keeps the AND/OR tree structure. Unknown fields,
/// unsupported operators and unparsable values compile fail-closed as FALSE.
/// </summary>
public sealed class CrmAudienceSqlCompilerTests
{
    private const string TextField = "note";
    private const string NumberField = "score";
    private const string DateField = "joined_on";
    private const string BooleanField = "is_vip";
    private const string SelectField = "tier";

    private static readonly Guid OrganizationId = Guid.Parse("0192f5a1-0000-7000-8000-000000000001");
    private static readonly Guid FirstId = Guid.Parse("0192f5a1-0000-7000-8000-000000000011");
    private static readonly Guid SecondId = Guid.Parse("0192f5a1-0000-7000-8000-000000000012");
    private static readonly Guid ThirdId = Guid.Parse("0192f5a1-0000-7000-8000-000000000013");
    private static readonly DateTime AsOf = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly IReadOnlyDictionary<string, CrmCustomFieldMetadata> Metadata =
        new Dictionary<string, CrmCustomFieldMetadata>(StringComparer.Ordinal)
        {
            [TextField] = new(TextField, CrmCustomFieldTypes.Text, [], IsArchived: false),
            [NumberField] = new(NumberField, CrmCustomFieldTypes.Number, [], IsArchived: false),
            [DateField] = new(DateField, CrmCustomFieldTypes.Date, [], IsArchived: false),
            [BooleanField] = new(BooleanField, CrmCustomFieldTypes.Boolean, [], IsArchived: false),
            [SelectField] = new(SelectField, CrmCustomFieldTypes.Select, ["gold", "silver"], IsArchived: false),
        };

    [Fact]
    public void Compile_EmptyFilter_UsesEligibleContactBaseAndOrganizationParameter()
    {
        var (where, parameters) = Compile(CrmAudienceFilter.Empty);

        where.Should().Be(
            "c.\"organization_id\" = @org AND c.\"deleted_at\" IS NULL AND c.\"email_normalized\" IS NOT NULL");
        parameters.Should().ContainSingle();
        parameters[0].ParameterName.Should().Be("org");
        parameters[0].NpgsqlDbType.Should().Be(NpgsqlDbType.Uuid);
        parameters[0].Value.Should().Be(OrganizationId);
    }

    [Fact]
    public void Compile_CrmCriteria_BindsEveryValueAsTypedParameterWithoutInterpolation()
    {
        var injection = "DE' OR 1=1 --";
        var filter = new CrmAudienceFilter
        {
            OwnerUserIds = [FirstId],
            CountryCodes = ["DE", injection],
            TagIds = [SecondId, ThirdId, SecondId],
            LastOrderAtMinUtc = AsOf.AddDays(-30),
            DealStageIds = [ThirdId],
        };

        var (where, parameters) = Compile(filter);

        where.Should().Contain("c.\"owner_user_id\" = ANY(@p1)");
        where.Should().Contain("c.\"country\" = ANY(@p2)");
        where.Should().Contain("COUNT(DISTINCT ct.\"tag_id\")");
        where.Should().Contain("ct.\"tag_id\" = ANY(@p3)");
        where.Should().Contain("= @p4");
        where.Should().Contain("c.\"last_order_at\" >= @p5");
        where.Should().Contain("d.\"stage_id\" = ANY(@p6)");
        where.Should().NotContain(injection);
        var countries = parameters.Single(parameter => parameter.ParameterName == "p2");
        countries.NpgsqlDbType.Should().Be(NpgsqlDbType.Array | NpgsqlDbType.Text);
        countries.Value.Should().BeOfType<string[]>().Which.Should().Equal("DE", injection);
        parameters.Single(parameter => parameter.ParameterName == "p1").Value.Should().BeOfType<Guid[]>().Which
            .Should().Equal(FirstId);
        parameters.Single(parameter => parameter.ParameterName == "p3").Value.Should().BeOfType<Guid[]>().Which
            .Should().Equal(SecondId, ThirdId);
        parameters.Single(parameter => parameter.ParameterName == "p4").Value.Should().Be(2);
        parameters.Single(parameter => parameter.ParameterName == "p5").NpgsqlDbType.Should().Be(NpgsqlDbType.TimestampTz);
        parameters.Single(parameter => parameter.ParameterName == "p6").Value.Should().BeOfType<Guid[]>().Which
            .Should().Equal(ThirdId);
    }

    [Fact]
    public void Compile_NestedGroups_PreserveAndOrStructure()
    {
        var filter = new CrmAudienceFilter
        {
            Match = CrmAudienceMatchModes.Any,
            OwnerUserIds = [FirstId],
            Groups =
            [
                new CrmAudienceFilter
                {
                    Match = CrmAudienceMatchModes.All,
                    CountryCodes = ["DE"],
                    TagIds = [SecondId],
                },
                new CrmAudienceFilter
                {
                    Match = CrmAudienceMatchModes.All,
                    CountryCodes = ["FR"],
                    LastOrderAtMinUtc = AsOf.AddDays(-30),
                },
            ],
        };

        var (where, _) = Compile(filter);

        where.Should().Contain(" AND (");
        where.Should().Contain(" OR ");
        where.Should().Contain("(c.\"country\" = ANY(@p");
        where.Should().Contain("c.\"owner_user_id\" = ANY(@p1)");
    }

    [Fact]
    public void Compile_IncludedContactIdSets_EmptySetIsFalseAndNonEmptySetIsAnyMatch()
    {
        var withMembers = new CrmAudienceFilter
        {
            IncludedContactIdSets = [[FirstId, SecondId], [ThirdId]],
        };
        var withEmpty = new CrmAudienceFilter { IncludedContactIdSets = [[]] };

        var (membersWhere, membersParameters) = Compile(withMembers);
        var (emptyWhere, emptyParameters) = Compile(withEmpty);

        membersWhere.Should().Contain("c.\"id\" = ANY(@p1)");
        membersWhere.Should().Contain("c.\"id\" = ANY(@p2)");
        membersParameters[1].Value.Should().BeOfType<Guid[]>().Which.Should().Equal(FirstId, SecondId);
        emptyWhere.Should().EndWith("(FALSE)");
        emptyParameters.Should().ContainSingle();
    }

    [Theory]
    [InlineData(CrmCustomFieldOperators.Eq, "hello", "{\"note\":\"hello\"}")]
    [InlineData(CrmCustomFieldOperators.Neq, "hello", "{\"note\":\"hello\"}")]
    public void Compile_TextFieldEquality_UsesTypedJsonbContainment(string operation, string value, string expectedJson)
    {
        var filter = Filter(new CrmCustomFieldFilter(TextField, operation, value));

        var (where, parameters) = Compile(filter);

        where.Should().NotContain(TextField);
        where.Should().Contain("c.\"custom_fields\" @> @p1");
        if (operation == CrmCustomFieldOperators.Neq)
        {
            where.Should().Contain("NOT (c.\"custom_fields\" @> @p1)");
        }

        parameters.Single(parameter => parameter.ParameterName == "p1").NpgsqlDbType.Should().Be(NpgsqlDbType.Jsonb);
        parameters.Single(parameter => parameter.ParameterName == "p1").Value.Should().Be(expectedJson);
    }

    [Fact]
    public void Compile_TextContains_UsesBoundKeyAndEscapedIlikeParameter()
    {
        var value = "50%_off\\x";
        var filter = Filter(new CrmCustomFieldFilter(TextField, CrmCustomFieldOperators.Contains, value));

        var (where, parameters) = Compile(filter);

        where.Should().Contain("jsonb_typeof(c.\"custom_fields\" -> @p1) = 'string'");
        where.Should().Contain("ILIKE @p2 ESCAPE '\\'");
        where.Should().NotContain(value);
        parameters[1].NpgsqlDbType.Should().Be(NpgsqlDbType.Text);
        parameters[1].Value.Should().Be(TextField);
        parameters[2].NpgsqlDbType.Should().Be(NpgsqlDbType.Text);
        parameters[2].Value.Should().Be("%50\\%\\_off\\\\x%");
    }

    [Theory]
    [InlineData(CrmCustomFieldOperators.Gt, ">")]
    [InlineData(CrmCustomFieldOperators.Gte, ">=")]
    [InlineData(CrmCustomFieldOperators.Lt, "<")]
    [InlineData(CrmCustomFieldOperators.Lte, "<=")]
    public void Compile_NumberComparison_UsesNumericGuardAndNumericParameter(string operation, string sqlOperator)
    {
        var filter = Filter(new CrmCustomFieldFilter(NumberField, operation, "12.5"));

        var (where, parameters) = Compile(filter);

        where.Should().Contain("CASE WHEN jsonb_typeof(c.\"custom_fields\" -> @p1) = 'number'");
        where.Should().Contain($"THEN (c.\"custom_fields\" ->> @p1)::numeric {sqlOperator} @p2 ELSE FALSE END");
        parameters[2].NpgsqlDbType.Should().Be(NpgsqlDbType.Numeric);
        parameters[2].Value.Should().Be(12.5m);
    }

    [Fact]
    public void Compile_NumberEquality_SerializesTypedJsonbNumber()
    {
        var filter = Filter(new CrmCustomFieldFilter(NumberField, CrmCustomFieldOperators.Eq, "42"));

        var (_, parameters) = Compile(filter);

        parameters[1].NpgsqlDbType.Should().Be(NpgsqlDbType.Jsonb);
        parameters[1].Value.Should().Be("{\"score\":42}");
    }

    [Fact]
    public void Compile_DateComparison_UsesFormatGuardAndDateParameter()
    {
        var filter = Filter(new CrmCustomFieldFilter(DateField, CrmCustomFieldOperators.Gte, "2026-01-15"));

        var (where, parameters) = Compile(filter);

        where.Should().Contain("CASE WHEN jsonb_typeof(c.\"custom_fields\" -> @p1) = 'string'");
        where.Should().Contain(@"AND (c.""custom_fields"" ->> @p1) ~ '^\d{4}-\d{2}-\d{2}$'");
        where.Should().Contain("THEN (c.\"custom_fields\" ->> @p1)::date >= @p2 ELSE FALSE END");
        parameters[2].NpgsqlDbType.Should().Be(NpgsqlDbType.Date);
        parameters[2].Value.Should().Be(new DateOnly(2026, 1, 15));
    }

    [Fact]
    public void Compile_BooleanAndSelectEquality_SerializeTypedJsonbValues()
    {
        var booleanFilter = Filter(new CrmCustomFieldFilter(BooleanField, CrmCustomFieldOperators.Eq, "true"));
        var selectFilter = Filter(new CrmCustomFieldFilter(SelectField, CrmCustomFieldOperators.Eq, "gold"));
        var invalidOptionFilter = Filter(new CrmCustomFieldFilter(SelectField, CrmCustomFieldOperators.Eq, "bronze"));

        var (_, booleanParameters) = Compile(booleanFilter);
        var (_, selectParameters) = Compile(selectFilter);
        var (invalidWhere, invalidParameters) = Compile(invalidOptionFilter);

        booleanParameters[1].Value.Should().Be("{\"is_vip\":true}");
        selectParameters[1].Value.Should().Be("{\"tier\":\"gold\"}");
        invalidWhere.Should().EndWith("(FALSE)");
        invalidParameters.Should().ContainSingle();
    }

    [Theory]
    [InlineData(CrmCustomFieldOperators.IsSet)]
    [InlineData(CrmCustomFieldOperators.IsNotSet)]
    public void Compile_SetOperators_UseBoundKeyAndNullAwareJsonbTypeOf(string operation)
    {
        var filter = Filter(new CrmCustomFieldFilter(TextField, operation));

        var (where, parameters) = Compile(filter);

        where.Should().NotContain(TextField);
        where.Should().Contain("c.\"custom_fields\" ? @p1");
        where.Should().Contain("jsonb_typeof(c.\"custom_fields\" -> @p1)");
        parameters[1].NpgsqlDbType.Should().Be(NpgsqlDbType.Text);
        parameters[1].Value.Should().Be(TextField);
        parameters.Should().HaveCount(2);
    }

    [Fact]
    public void Compile_UnknownKeyUnsupportedOperatorOrInvalidValue_FailsClosedAsFalse()
    {
        var unknownKey = Filter(new CrmCustomFieldFilter("unknown_field", CrmCustomFieldOperators.Eq, "x"));
        var textGt = Filter(new CrmCustomFieldFilter(TextField, CrmCustomFieldOperators.Gt, "x"));
        var numberContains = Filter(new CrmCustomFieldFilter(NumberField, CrmCustomFieldOperators.Contains, "1"));
        var badNumber = Filter(new CrmCustomFieldFilter(NumberField, CrmCustomFieldOperators.Gte, "abc"));
        var badDate = Filter(new CrmCustomFieldFilter(DateField, CrmCustomFieldOperators.Lte, "18/12/2026"));
        var badBoolean = Filter(new CrmCustomFieldFilter(BooleanField, CrmCustomFieldOperators.Eq, "yes"));
        var unknownOperator = Filter(new CrmCustomFieldFilter(TextField, "between", "a"));

        Compile(unknownKey).Where.Should().EndWith("(FALSE)");
        Compile(unknownKey).Parameters.Should().ContainSingle();
        Compile(textGt).Where.Should().EndWith("(FALSE)");
        Compile(numberContains).Where.Should().EndWith("(FALSE)");
        Compile(badNumber).Where.Should().EndWith("(FALSE)");
        Compile(badDate).Where.Should().EndWith("(FALSE)");
        Compile(badBoolean).Where.Should().EndWith("(FALSE)");
        Compile(unknownOperator).Where.Should().EndWith("(FALSE)");
    }

    [Fact]
    public void Compile_InvalidMatchMode_FailsClosedAsFalse()
    {
        var filter = new CrmAudienceFilter { Match = "sometimes", CountryCodes = ["DE"] };

        var (where, parameters) = Compile(filter);

        where.Should().EndWith("(FALSE)");
        parameters.Should().HaveCount(2);
    }

    private static CrmAudienceFilter Filter(CrmCustomFieldFilter customField) => new() { CustomFields = [customField] };

    private static (string Where, IReadOnlyList<NpgsqlParameter> Parameters) Compile(CrmAudienceFilter filter) =>
        CrmAudienceSqlCompiler.Compile(OrganizationId, filter, Metadata);
}
