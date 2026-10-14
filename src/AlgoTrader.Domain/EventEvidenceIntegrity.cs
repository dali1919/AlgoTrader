using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace AlgoTrader.Domain;

public static class EventEvidenceIntegrity
{
    public static EventValidationRequest Canonicalize(EventValidationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateIdentity(request.Id, request.EventId, request.Category, request.Reviewer, request.Method, request.Rationale);
        Require(request.Evidence is { Length: > 0 and <= 20 }, "A validation needs bounded documentary evidence.");
        Require(request.Evidence.All(item => item is not null && ValidText(item.DocumentVersionId, 300)
            && ValidHash(item.ExpectedContentHash) && ValidProse(item.Excerpt, 4000)), "Invalid evidence request.");
        Require(request.Evidence.Select(item => item.DocumentVersionId).Distinct(StringComparer.Ordinal).Count() == request.Evidence.Length,
            "Duplicate document version reference.");
        return request with
        {
            ReviewedAt = request.ReviewedAt.ToUniversalTime(),
            Evidence = request.Evidence.Select(item => item with
            {
                ExpectedContentHash = item.ExpectedContentHash.ToUpperInvariant()
            }).OrderBy(item => item.DocumentVersionId, StringComparer.Ordinal).ToArray()
        };
    }

    public static EventEvidenceValidation Canonicalize(EventEvidenceValidation validation)
    {
        ArgumentNullException.ThrowIfNull(validation);
        ValidateIdentity(validation.Id, validation.EventId, validation.Category, validation.Reviewer, validation.Method, validation.Rationale);
        Require(validation.RecordedAt >= validation.ReviewedAt, "Validation cannot be recorded before its review.");
        Require(validation.Evidence is { Length: > 0 and <= 20 }, "A validation needs bounded documentary evidence.");
        foreach (var item in validation.Evidence)
        {
            Require(item is not null && ValidText(item.DocumentVersionId, 300) && ValidHash(item.ContentHash)
                && ValidProse(item.Excerpt, 4000) && item.PublishedAt <= item.AvailableAt && item.AvailableAt <= validation.ReviewedAt
                && Uri.TryCreate(item.SourceUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps,
                "Invalid or unavailable frozen document evidence.");
        }

        Require(validation.Evidence.Select(item => item.DocumentVersionId).Distinct(StringComparer.Ordinal).Count() == validation.Evidence.Length,
            "Duplicate frozen document version.");
        return validation with
        {
            ReviewedAt = validation.ReviewedAt.ToUniversalTime(),
            RecordedAt = validation.RecordedAt.ToUniversalTime(),
            Evidence = validation.Evidence.Select(item => item with
            {
                PublishedAt = item.PublishedAt.ToUniversalTime(),
                AvailableAt = item.AvailableAt.ToUniversalTime(),
                ContentHash = item.ContentHash.ToUpperInvariant()
            }).OrderBy(item => item.DocumentVersionId, StringComparer.Ordinal).ToArray()
        };
    }

    public static TrainingEvidenceLink[] ValidateLinks(TrainingDatasetSnapshot snapshot)
    {
        Require(snapshot.EvidenceLinks is { Length: > 0 and <= 20000 }, "Strict lineage needs evidence links.");
        var observations = snapshot.Observations.ToDictionary(item => (item.EventId, item.AsOf.UtcTicks));
        var labels = snapshot.Labels.ToDictionary(item => (item.EventId, item.AsOf.UtcTicks));
        var featureKeys = new HashSet<(string EventId, long AsOf)>();
        var labelKeys = new HashSet<(string EventId, long AsOf)>();
        var uniqueLinks = new HashSet<(string EventId, long AsOf, string Purpose, string? Document)>();
        var validations = new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new List<TrainingEvidenceLink>();
        foreach (var link in snapshot.EvidenceLinks!)
        {
            Require(link is not null && link.Validation is not null, "Missing evidence validation.");
            var validation = Canonicalize(link!.Validation);
            var key = (link.EventId, link.AsOf.UtcTicks);
            Require(observations.TryGetValue(key, out var observation) && link.EventId == validation.EventId
                && snapshot.Category == validation.Category, "Evidence link does not match the dataset event.");
            var json = JsonSerializer.Serialize(validation);
            Require(!validations.TryGetValue(validation.Id, out var existing) || existing == json,
                "Conflicting contents for a validation version ID.");
            validations[validation.Id] = json;
            Require(uniqueLinks.Add((link.EventId, link.AsOf.UtcTicks, link.Purpose, link.DocumentVersionId)), "Duplicate evidence link.");
            if (link.Purpose == "feature")
            {
                var document = validation.Evidence.SingleOrDefault(item => item.DocumentVersionId == link.DocumentVersionId);
                Require(document is not null && document.AvailableAt <= observation!.AvailableAt,
                    "Feature evidence must be available by the feature availability timestamp.");
                featureKeys.Add(key);
            }
            else
            {
                Require(link.Purpose == "label" && link.DocumentVersionId is null && labels.TryGetValue(key, out var label)
                    && validation.Occurred == label.Occurred && validation.RecordedAt <= label.AvailableAt,
                    "Label evidence must match the outcome and be recorded before label availability.");
                labelKeys.Add(key);
            }

            result.Add(link with
            {
                AsOf = link.AsOf.ToUniversalTime(),
                Validation = validation
            });
        }

        Require(observations.Keys.All(featureKeys.Contains) && labels.Keys.All(labelKeys.Contains),
            "Strict datasets require evidence for every feature observation and outcome label.");
        return result.OrderBy(link => link.AsOf).ThenBy(link => link.EventId, StringComparer.Ordinal)
            .ThenBy(link => link.Purpose, StringComparer.Ordinal).ThenBy(link => link.DocumentVersionId, StringComparer.Ordinal).ToArray();
    }

    private static void ValidateIdentity(string id, string eventId, string category, string reviewer, string method, string rationale)
    {
        Require(ValidText(id, 128) && ValidText(eventId, 150) && ValidText(category, 100)
            && ValidText(reviewer, 256) && ValidText(method, 256) && ValidProse(rationale, 4000), "Invalid event validation metadata.");
    }

    private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
    private static bool ValidText(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim() && !value.Any(char.IsControl);
    private static bool ValidProse(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum;

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }
}
