using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Parley.IntegrationTests.Insights.Scoring.Support;

/// <summary>
/// In-process stand-in for the scoring service, answering the contract's routes. A test scripts it: which subjects are
/// rejected, whether every item is rejected, which status a score call is refused with, and which contacts are marked
/// do-not-disturb. Every uplift request is recorded, so a test can check the batching and the pinned model version.
/// </summary>
public sealed class FakeScoringService : HttpMessageHandler
{
    public const string ModelName = "crm_uplift";

    public const string ModelVersion = "crm_uplift-test-v1";

    public const string ClvModelName = "clv_bgnbd_gg";

    public const string ClvModelVersion = "clv_bgnbd_gg-test-v1";

    public const decimal DefaultClv = 100m;

    public const decimal DefaultPAlive = 0.8m;

    /// <summary>A version the registry knows but that has no evaluation report; the service answers it with a not-found.</summary>
    public const string VersionWithoutEvaluation = "crm_uplift-test-v0";

    public const string KeyHeader = "X-Parley-Ml-Key";

    public const int FeatureSchemaVersion = 1;

    public const decimal Uplift = 0.2m;

    /// <summary>The learner the registry reports for the uplift model.</summary>
    public const string Learner = "t_learner";

    private const string ExpectedKey = "test-key";

    private const string ProvenanceTrained = "semi_synthetic";

    private const string SegmentPersuadable = "persuadable";

    private const string SegmentDoNotDisturb = "do_not_disturb";

    private const string EvaluationPrefix = "models/";

    private const string EvaluationSuffix = "/evaluation";

    private const string RejectionCode = "ml.request.invalid_features";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly List<int> _uplifts = [];

    private readonly List<string?> _requestedVersions = [];

    private int _evaluationRequests;

    /// <summary>Subject ids (contact ids) the service rejects.</summary>
    public HashSet<string> RejectedSubjects { get; } = [];

    /// <summary>Subject ids (contact ids) the service marks do-not-disturb.</summary>
    public HashSet<string> DoNotDisturbSubjects { get; } = [];

    /// <summary>When true, the registry also serves a CLV model and the CLV score route answers.</summary>
    public bool IncludeClvModel { get; set; }

    /// <summary>Per-subject CLV responses; a subject without an entry gets the default value and probability alive.</summary>
    public Dictionary<string, (decimal Clv, decimal PAlive)> ClvScores { get; } = [];

    /// <summary>When true, every item of every score request is rejected.</summary>
    public bool RejectAll { get; set; }

    /// <summary>When set, score requests are refused with this status instead of scored.</summary>
    public HttpStatusCode? RefuseWith { get; set; }

    /// <summary>When set, the model registry request is refused with this status.</summary>
    public HttpStatusCode? RefuseModelsWith { get; set; }

    /// <summary>When true, the registry answers with no models: the service no longer serves what it served before.</summary>
    public bool HideModels { get; set; }

    /// <summary>When true, the uplift manifest entry omits <c>segment_rules</c>, as an older service would.</summary>
    public bool OmitSegmentRules { get; set; }

    /// <summary>
    /// Runs once before the next uplift response. A test uses it to change the run while the runner works, for example to
    /// end the run as failed before the swap.
    /// </summary>
    public Func<Task>? BeforeUpliftResponseAsync { get; set; }

    /// <summary>Number of evaluation reads that reached the service; a cached read does not count.</summary>
    public int EvaluationRequests => _evaluationRequests;

    /// <summary>Number of items of each uplift request, in order.</summary>
    public IReadOnlyList<int> UpliftBatchSizes => _uplifts.ToArray();

    /// <summary>The model version each uplift request asked for, in order; null when the request left it to the service.</summary>
    public IReadOnlyList<string?> RequestedVersions => _requestedVersions.ToArray();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!request.Headers.TryGetValues(KeyHeader, out var keys) || !keys.Contains(ExpectedKey))
        {
            return Error(HttpStatusCode.Unauthorized, "ml.auth.invalid_key");
        }

        var path = request.RequestUri!.AbsolutePath.Trim('/');
        if (request.Method == HttpMethod.Get && path.StartsWith(EvaluationPrefix, StringComparison.Ordinal) && path.EndsWith(EvaluationSuffix, StringComparison.Ordinal))
        {
            return Evaluation(path[EvaluationPrefix.Length..^EvaluationSuffix.Length]);
        }

        return (request.Method.Method, path) switch
        {
            ("GET", "models") => RefuseModelsWith is { } refusal
                ? Error(refusal, "ml.models.unavailable")
                : Json(HttpStatusCode.OK, HideModels ? EmptyModels() : Models()),
            ("POST", "score/uplift") => await ScoreUpliftAsync(request, cancellationToken),
            ("POST", "score/clv") => IncludeClvModel
                ? await ScoreClvAsync(request, cancellationToken)
                : Error(HttpStatusCode.NotFound, "ml.score.unknown_model_version"),
            _ => Error(HttpStatusCode.NotFound, "ml.request.not_found"),
        };
    }

    private async Task<HttpResponseMessage> ScoreClvAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (RefuseWith is { } refusal)
        {
            return Error(refusal, refusal == HttpStatusCode.NotFound ? "ml.score.unknown_model_version" : "ml.score.feature_schema_mismatch");
        }

        using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        var requestedVersion = root.TryGetProperty("model_version", out var version) && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;
        var horizonDays = root.TryGetProperty("horizon_days", out var horizon) && horizon.TryGetInt32(out var days) ? days : 365;
        var scores = new List<Dictionary<string, object?>>();
        var rejected = new List<Dictionary<string, object?>>();
        foreach (var item in root.GetProperty("items").EnumerateArray())
        {
            var subject = item.GetProperty("subject_id").GetString()!;
            if (RejectAll || RejectedSubjects.Contains(subject))
            {
                rejected.Add(new Dictionary<string, object?> { ["subject_id"] = subject, ["code"] = RejectionCode, ["detail"] = "rejected by the fake" });
                continue;
            }

            var values = ClvScores.TryGetValue(subject, out var configured) ? configured : (DefaultClv, DefaultPAlive);
            scores.Add(new Dictionary<string, object?>
            {
                ["subject_id"] = subject,
                ["clv"] = values.Item1,
                ["p_alive"] = values.Item2,
                ["expected_purchases"] = 2m,
                ["expected_avg_value"] = values.Item1 / 2m,
                ["horizon_days"] = horizonDays,
            });
        }

        return Json(HttpStatusCode.OK, new Dictionary<string, object?>
        {
            ["model_name"] = ClvModelName,
            ["model_version"] = requestedVersion ?? ClvModelVersion,
            ["feature_schema_version"] = FeatureSchemaVersion,
            ["provenance"] = ProvenanceTrained,
            ["scores"] = scores,
            ["rejected"] = rejected,
        });
    }

    private async Task<HttpResponseMessage> ScoreUpliftAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (RefuseWith is { } refusal)
        {
            return Error(refusal, refusal == HttpStatusCode.NotFound ? "ml.score.unknown_model_version" : "ml.score.feature_schema_mismatch");
        }

        if (BeforeUpliftResponseAsync is { } hook)
        {
            BeforeUpliftResponseAsync = null;
            await hook();
        }

        using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var root = document.RootElement;
        var items = root.GetProperty("items").EnumerateArray().ToList();
        var requestedVersion = root.TryGetProperty("model_version", out var version) && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;
        _uplifts.Add(items.Count);
        _requestedVersions.Add(requestedVersion);

        var scores = new List<Dictionary<string, object?>>();
        var rejected = new List<Dictionary<string, object?>>();
        foreach (var item in items)
        {
            var subject = item.GetProperty("subject_id").GetString()!;
            if (RejectAll || RejectedSubjects.Contains(subject))
            {
                rejected.Add(new Dictionary<string, object?> { ["subject_id"] = subject, ["code"] = RejectionCode, ["detail"] = "rejected by the fake" });
                continue;
            }

            scores.Add(new Dictionary<string, object?>
            {
                ["subject_id"] = subject,
                ["uplift"] = Uplift,
                ["p_treated"] = 0.3m,
                ["p_control"] = 0.1m,
                ["segment"] = DoNotDisturbSubjects.Contains(subject) ? SegmentDoNotDisturb : SegmentPersuadable,
            });
        }

        return Json(HttpStatusCode.OK, new Dictionary<string, object?>
        {
            ["model_name"] = ModelName,
            ["model_version"] = requestedVersion ?? ModelVersion,
            ["feature_schema_version"] = FeatureSchemaVersion,
            ["provenance"] = ProvenanceTrained,
            ["scores"] = scores,
            ["rejected"] = rejected,
        });
    }

    private HttpResponseMessage Evaluation(string version)
    {
        Interlocked.Increment(ref _evaluationRequests);
        if (version == ModelVersion)
        {
            return Json(HttpStatusCode.OK, EvaluationBody());
        }

        return version == VersionWithoutEvaluation
            ? Error(HttpStatusCode.NotFound, "ml.evaluation.not_found")
            : Error(HttpStatusCode.NotFound, "ml.score.unknown_model_version");
    }

    private static Dictionary<string, object?> EvaluationBody()
    {
        var points = Enumerable.Range(0, 21)
            .Select(index => new Dictionary<string, object?>
            {
                ["share"] = index / 20.0,
                ["model"] = index / 200.0,
                ["random"] = index / 400.0,
                ["perfect"] = index == 0 ? null : index / 150.0,
            })
            .ToList();
        var deciles = Enumerable.Range(1, 10)
            .Select(decile => new Dictionary<string, object?>
            {
                ["decile"] = decile,
                ["rows"] = 120,
                ["predicted_uplift"] = 0.2 - (0.02 * decile),
                ["true_uplift"] = null,
                ["observed_uplift"] = 0.18 - (0.02 * decile),
                ["ci_low"] = 0.1 - (0.02 * decile),
                ["ci_high"] = 0.26 - (0.02 * decile),
            })
            .ToList();
        return new Dictionary<string, object?>
        {
            ["model_version"] = ModelVersion,
            ["learner"] = Learner,
            ["split"] = "test",
            ["rows"] = 1200,
            ["data_kind"] = "semi_synthetic",
            ["scenario"] = "product",
            ["metrics"] = new[]
            {
                new Dictionary<string, object?> { ["key"] = "share_of_perfect_gain", ["value"] = 0.91, ["ci_low"] = 0.88, ["ci_high"] = 0.94 },
                new Dictionary<string, object?> { ["key"] = "pehe", ["value"] = 0.031, ["ci_low"] = null, ["ci_high"] = null },
            },
            ["curves"] = new Dictionary<string, object?>
            {
                ["qini"] = new Dictionary<string, object?> { ["points"] = points },
                ["uplift"] = new Dictionary<string, object?> { ["points"] = points },
            },
            ["deciles"] = deciles,
        };
    }

    private static Dictionary<string, object?> EmptyModels() => new() { ["models"] = Array.Empty<object>() };

    private Dictionary<string, object?> Models()
    {
        var models = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["model_name"] = ModelName,
                ["version"] = ModelVersion,
                ["kind"] = "uplift",
                ["feature_schema_version"] = FeatureSchemaVersion,
                ["provenance"] = ProvenanceTrained,
                ["trained_at"] = "2026-11-01T00:00:00Z",
                ["metrics"] = new Dictionary<string, object?>(),
                ["segment_rules"] = OmitSegmentRules
                    ? null
                    : new Dictionary<string, object?>
                    {
                        ["do_not_disturb_uplift_below"] = -1.0m,
                        ["persuadable_uplift_at_least"] = 0.1m,
                        ["sure_thing_control_rate_at_least"] = 0.35m,
                    },
                ["learner"] = Learner,
                ["is_default"] = true,
                ["status"] = "available",
                ["error_code"] = null,
            },
        };
        if (IncludeClvModel)
        {
            models.Add(new Dictionary<string, object?>
            {
                ["model_name"] = ClvModelName,
                ["version"] = ClvModelVersion,
                ["kind"] = "clv",
                ["feature_schema_version"] = FeatureSchemaVersion,
                ["provenance"] = ProvenanceTrained,
                ["trained_at"] = "2026-11-02T00:00:00Z",
                ["metrics"] = new Dictionary<string, object?>(),
                ["segment_rules"] = null,
                ["learner"] = null,
                ["is_default"] = true,
                ["status"] = "available",
                ["error_code"] = null,
            });
        }

        return new Dictionary<string, object?> { ["models"] = models };
    }

    private static HttpResponseMessage Error(HttpStatusCode status, string code) =>
        Json(status, new Dictionary<string, object?> { ["code"] = code, ["detail"] = "fake refusal", ["trace_id"] = Guid.NewGuid().ToString("D") });

    private static HttpResponseMessage Json(HttpStatusCode status, object body)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonOptions), Encoding.UTF8),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return response;
    }
}
