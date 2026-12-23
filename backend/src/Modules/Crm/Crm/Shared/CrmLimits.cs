namespace Parley.Crm.Shared;

/// <summary>
/// Input and column limits of the CRM module. Validators and column mappings read the same
/// values, so a request cannot pass validation and then overflow a column.
/// </summary>
public static class CrmLimits
{
    public const int PersonNameMaximumLength = 100;

    public const int EmailMaximumLength = 254;

    public const int PhoneMaximumLength = 32;

    public const int JobTitleMaximumLength = 100;

    public const int CityMaximumLength = 100;

    public const int CountryCodeLength = 2;

    public const int CompanyNameMaximumLength = 200;

    public const int DomainMaximumLength = 253;

    public const int IndustryMaximumLength = 100;

    public const int TagNameMaximumLength = 50;

    public const int TagColorMinimumIndex = 0;

    public const int TagColorMaximumIndex = 4;

    public const int SourceMaximumLength = 32;

    /// <summary>Source-side reference of a contact or an order (demo seed rows, imported ids).</summary>
    public const int ExternalRefMaximumLength = 64;

    /// <summary>Length of the order list search text (invoice number).</summary>
    public const int OrderSearchMaximumLength = 64;
    /// <summary>Most lines one manually recorded order holds.</summary>
    public const int OrderLineCountMaximum = 10000;
    /// <summary>Largest order total: below 2^53 hundredths, so every amount is an exact JSON number in the browser.</summary>
    public const decimal OrderTotalMaximum = 999_999_999_999.99m;

    /// <summary>Largest raw body of an inbound order webhook request.</summary>
    public const int OrderWebhookMaximumBodyBytes = 256 * 1024;

    /// <summary>Column length of a webhook signing secret.</summary>
    public const int OrderWebhookSecretMaximumLength = 128;

    /// <summary>Column length of the displayed prefix of a webhook signing secret.</summary>
    public const int OrderWebhookSecretPrefixMaximumLength = 16;


    /// <summary>
    /// Most contacts one segment filter of the contact list reads. A larger segment answers with a validation failure on
    /// the segment field instead of an unbounded id list.
    /// </summary>
    public const int ContactSegmentFilterMaximum = 10000;

    public const int SearchMaximumLength = 100;

    /// <summary>Shortest search term; shorter terms match too much to rank usefully.</summary>
    public const int SearchMinimumLength = 2;

    /// <summary>Most hits returned by one search request, across all kinds.</summary>
    public const int SearchResultMaximumCount = 20;

    /// <summary>Word similarity (pg_trgm) a record name needs to match a term that has no full-text hit. Tolerates a transposed or missing letter.</summary>
    public const double SearchTypoSimilarityThreshold = 0.3;

    public const int ExportStatusMaximumLength = 16;

    public const int ExportFileNameMaximumLength = 64;

    /// <summary>Largest JSON request body of an import preview or start request: a 2 MiB CSV plus JSON escaping.</summary>
    public const int ImportRequestMaximumBytes = 4 * 1024 * 1024;

    public const int ImportKindMaximumLength = 16;

    public const int ImportStatusMaximumLength = 16;

    public const int ImportDuplicateModeMaximumLength = 16;

    public const int ImportDelimiterMaximumLength = 4;

    public const int ImportCultureMaximumLength = 16;

    public const int ImportFileNameMaximumLength = 64;

    public const int ImportErrorCodeMaximumLength = 128;

    /// <summary>Expired imports removed per cleanup batch.</summary>
    public const int ImportCleanupBatchSize = 500;

    /// <summary>How long an export and its download link stay valid after the request.</summary>
    public static readonly TimeSpan ContactExportLinkLifetime = TimeSpan.FromHours(1);

    /// <summary>Expired exports removed per cleanup pass.</summary>
    public const int ContactExportCleanupBatchSize = 500;

    public const int BulkMaximumCount = 200;

    public const int BulkTagsMaximumCount = 50;

    public const int SavedViewNameMaximumLength = 100;

    public const int SavedViewTableKeyMaximumLength = 32;

    public const int SavedViewsPerUserTableMaximum = 50;

    public const int SavedViewHiddenColumnsMaximum = 30;

    public const int SavedViewFilterValueMaximumLength = 128;

    public const int SavedViewColumnKeyMaximumLength = 64;

    /// <summary>Owners returned by a lookup when the request gives no limit.</summary>
    public const int OwnerLookupDefaultLimit = 20;

    /// <summary>Most owners one lookup returns.</summary>
    public const int OwnerLookupMaximumLimit = 50;

    public const int CustomFieldKeyMaximumLength = 40;

    public const int CustomFieldEntityTypeMaximumLength = 32;

    public const int CustomFieldFieldTypeMaximumLength = 32;

    public const int CustomFieldLabelMaximumLength = 100;

    public const int CustomFieldOptionMaximumLength = 100;

    public const int CustomFieldOptionsMaximumCount = 50;

    public const int CustomFieldTextMaximumLength = 1000;

    public const int CustomFieldsPerEntityMaximumCount = 30;

    public const int PipelineNameMaximumLength = 100;

    public const int PipelineStageNameMaximumLength = 50;

    /// <summary>Longest resource key of a system-provided pipeline or stage name, such as the default stage names.</summary>
    public const int PipelineSystemKeyMaximumLength = 64;

    /// <summary>Most stages one pipeline holds, open and closed stages together.</summary>
    public const int PipelineStageMaximumCount = 12;

    /// <summary>Length of a stage colour: the number sign and six hex digits.</summary>
    public const int StageColorMaximumLength = 7;

    /// <summary>Stage colour as the API accepts it: a number sign and six hex digits in either letter case.</summary>
    public const string StageColorInputPattern = "^#[0-9a-fA-F]{6}$";

    /// <summary>Stage colour as it is stored and checked by the database: lowercase digits only.</summary>
    public const string StageColorStoredPattern = "^#[0-9a-f]{6}$";

    public const int StageProbabilityMaximumBps = 10000;

    /// <summary>Position given to a stage while its final place is written in the same transaction; below every real position.</summary>
    public const int TemporaryStagePosition = -1_000_000;

    public const int DealTitleMaximumLength = 200;

    public const int DealLostReasonMaximumLength = 500;

    public const int CurrencyCodeLength = 3;

    public const int MoneyPrecision = 18;

    public const int MoneyScale = 2;

    /// <summary>Largest amount a deal can hold: the precision of the money column.</summary>
    public const decimal DealAmountMaximum = 9_999_999_999_999_999.99m;

    /// <summary>Distance between neighbouring board positions after a renumbering.</summary>
    public const long DealBoardPositionGap = 1024;

    public const int TaskTitleMaximumLength = 200;

    public const int TaskNotesMaximumLength = 2000;

    /// <summary>Column length of the task type code.</summary>
    public const int TaskTypeMaximumLength = 16;

    public const int NoteBodyMaximumLength = 4000;

    /// <summary>Tasks reminded per job pass for one organization.</summary>
    public const int TaskDueSoonBatchSize = 200;

    public const string EmptyJsonObject = "{}";

    public const string EmptyJsonArray = "[]";
}
