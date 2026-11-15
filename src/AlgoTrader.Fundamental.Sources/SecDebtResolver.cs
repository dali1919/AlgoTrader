using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.Sources;

public static class SecDebtResolver
{
    public const string Policy = FundamentalFeatureSnapshot.DebtQualificationPolicy;
    private const string Assets = "us-gaap_Assets";
    private const string Balance = "us-gaap_LiabilitiesAndStockholdersEquity";
    private const string Current = "us-gaap_LiabilitiesCurrent";
    private static readonly HashSet<string> DebtConcepts = new(StringComparer.Ordinal)
    {
        "us-gaap_ShortTermBorrowings", "us-gaap_ShortTermDebtCurrent",
        "us-gaap_CommercialPaper", "us-gaap_LongTermDebtCurrent", "us-gaap_LongTermDebtNoncurrent",
        "us-gaap_ShortTermBankLoansAndNotesPayable", "us-gaap_OtherShortTermBorrowings",
        "us-gaap_NotesPayableRelatedPartiesClassifiedCurrent", "us-gaap_NotesPayableRelatedPartiesNoncurrent",
        "us-gaap_LongTermNotesPayable", "us-gaap_ConvertibleDebtNoncurrent",
        "us-gaap_NotesPayableCurrent", "us-gaap_LinesOfCreditCurrent", "us-gaap_LoansAndNotesPayable",
        "us-gaap_LoansAndNotesPayableCurrent", "us-gaap_LoansAndNotesPayableNoncurrent"
    };

    internal static SecDebtResolution[] Resolve(JsonElement root, string cik, DateTimeOffset observedAt,
        string companyFactsHash, SecDebtCalculationSource[] sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Any(source => source is null) || sources.Select(source => source.Accession).Distinct().Count() != sources.Length)
        {
            throw new ArgumentException("One immutable calculation capture per accession is required.");
        }
        var graphs = new Dictionary<string, SecDebtCalculationNetwork[]>();
        var instances = new Dictionary<string, Dictionary<DateOnly, SecDebtInstanceFacts>>();
        var invalid = new HashSet<string>();
        foreach (var source in sources)
        {
            var compact = source.Accession.Replace("-", string.Empty, StringComparison.Ordinal);
            var expected = $"/Archives/edgar/data/{long.Parse(cik, CultureInfo.InvariantCulture)}/{compact}/";
            bool FilingUrl(string? url, bool allowSchema = false) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https"
                && uri.Host == "www.sec.gov" && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
                && uri.AbsolutePath.StartsWith(expected, StringComparison.Ordinal)
                && !Uri.UnescapeDataString(uri.AbsolutePath[expected.Length..]).Contains('/')
                && (uri.AbsolutePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    || (allowSchema && uri.AbsolutePath.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase)));
            if (compact.Length != 18 || compact.Any(character => !char.IsAsciiDigit(character))
                || !FilingUrl(source.Url, allowSchema: true)
                || !string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.Xml))), source.Sha256, StringComparison.OrdinalIgnoreCase)
                || source.ObservedAt.Offset != TimeSpan.Zero)
            {
                throw new ArgumentException("Calculation bytes, SEC filing identity and observation time must be bound.");
            }
            if (source.InstanceXml is not null || source.InstanceSha256 is not null || source.InstanceObservedAt is not null || source.InstanceUrl is not null)
            {
                if (source.InstanceXml is null || source.InstanceSha256 is null || source.InstanceObservedAt is null
                    || !FilingUrl(source.InstanceUrl)
                    || !string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.InstanceXml))), source.InstanceSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Instance bytes, exact filing and observation time must be bound together.");
                }
            }
            if (source.HtmlXml is not null || source.HtmlSha256 is not null || source.HtmlObservedAt is not null || source.HtmlUrl is not null)
            {
                if (source.HtmlXml is null || source.HtmlSha256 is null || source.HtmlObservedAt is null || source.HtmlUrl is null
                    || !Uri.TryCreate(source.HtmlUrl, UriKind.Absolute, out var htmlUri) || htmlUri.Scheme != "https"
                    || htmlUri.Host != "www.sec.gov" || !htmlUri.AbsolutePath.StartsWith(expected, StringComparison.Ordinal)
                    || !(htmlUri.AbsolutePath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) || htmlUri.AbsolutePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    || source.HtmlObservedAt.Value.Offset != TimeSpan.Zero
                    || !string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.HtmlXml))), source.HtmlSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Supplemental inline HTML bytes, filing URL and observation time must be bound together.");
                }
            }
            try
            {
                graphs.Add(source.Accession, SecDebtCalculationNetwork.Parse(source.Xml,
                    schemaExpected: source.Url.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase)));
                if (source.InstanceXml is not null)
                {
                    instances.Add(source.Accession, SecDebtInstanceFacts.Parse(source.InstanceXml, cik));
                }
            }
            catch (Exception error) when (error is ArgumentException or XmlException or KeyNotFoundException or FormatException or OverflowException)
            {
                invalid.Add(source.Accession);
            }
        }
        var groups = new Dictionary<(DateOnly End, string Accession), Dictionary<string, decimal?>>();
        var filedDates = new Dictionary<(DateOnly End, string Accession), DateOnly>();
        foreach (var taxonomy in root.GetProperty("facts").EnumerateObject())
        {
            foreach (var concept in taxonomy.Value.EnumerateObject())
            {
                if (!concept.Value.GetProperty("units").TryGetProperty("USD", out var units))
                {
                    continue;
                }
                foreach (var row in units.EnumerateArray())
                {
                    if (row.GetProperty("form").GetString() is not ("10-K" or "10-Q" or "10-K/A" or "10-Q/A")
                        || row.TryGetProperty("start", out var start) && start.ValueKind != JsonValueKind.Null)
                    {
                        continue;
                    }
                    var end = DateOnly.Parse(row.GetProperty("end").GetString()!, CultureInfo.InvariantCulture);
                    var filed = DateOnly.Parse(row.GetProperty("filed").GetString()!, CultureInfo.InvariantCulture);
                    var accession = row.GetProperty("accn").GetString()!;
                    if (end > filed)
                    {
                        continue;
                    }
                    var key = (end, accession);
                    if (!groups.TryGetValue(key, out var values))
                    {
                        values = new Dictionary<string, decimal?>(StringComparer.Ordinal);
                        groups.Add(key, values);
                        filedDates.Add(key, filed);
                    }
                    filedDates[key] = filed > filedDates[key] ? filed : filedDates[key];
                    var name = taxonomy.Name + "_" + concept.Name;
                    decimal? value = row.GetProperty("val").TryGetDecimal(out var amount) ? amount : null;
                    if (row.TryGetProperty("dimensions", out _) || row.TryGetProperty("segment", out _))
                    {
                        value = null;
                    }
                    if (values.TryGetValue(name, out var previous) && previous != value)
                    {
                        value = null;
                    }
                    values[name] = value;
                }
            }
        }
        var resolutions = new List<SecDebtResolution>();
        foreach (var group in groups.Where(group => group.Value.ContainsKey(Assets)).OrderBy(group => group.Key.End).ThenBy(group => group.Key.Accession, StringComparer.Ordinal))
        {
            var key = group.Key;
            var source = sources.SingleOrDefault(source => source.Accession == key.Accession);
            var firstObserved = source is not null && source.ObservedAt > observedAt ? source.ObservedAt : observedAt;
            if (source?.InstanceObservedAt > firstObserved)
            {
                firstObserved = source.InstanceObservedAt.Value;
            }
            var local = DateTime.SpecifyKind(filedDates[key].AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
            var available = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, TimeZoneInfo.FindSystemTimeZoneById("America/New_York")));
            var status = source is null ? "MissingCalculationSource" : invalid.Contains(key.Accession) ? "InvalidCalculationNetwork" : "MissingBalanceSheetNetwork";
            string? role = null;
            string reason = status;
            string[] components = [];
            decimal? debt = null;
            var values = group.Value;
            var radii = new Dictionary<string, decimal>();
            var nonNumeric = new HashSet<string>(StringComparer.Ordinal);
            if (source?.InstanceXml is not null)
            {
                if (instances.TryGetValue(key.Accession, out var dates) && dates.TryGetValue(key.End, out var facts))
                {
                    values = new Dictionary<string, decimal?>(facts.Values, StringComparer.Ordinal);
                    radii = facts.Radii;
                    nonNumeric = facts.NonNumeric;
                }
                else
                {
                    status = "MissingOrInvalidConsolidatedInstanceContext";
                    values = [];
                }
            }
            if (!invalid.Contains(key.Accession) && values.Count > 0 && graphs.TryGetValue(key.Accession, out var networks))
            {
                var candidates = networks.Where(network => network.Children.ContainsKey(Assets) && network.Children.ContainsKey(Balance)).ToArray();
                var assembleBoundBranches = candidates.Length == 0 && source?.InstanceXml is not null;
                if (assembleBoundBranches)
                {
                    candidates = networks.Where(network => network.Children.ContainsKey(Balance)).ToArray();
                }
                var accepted = new List<(string Role, string[] Components, decimal Debt, string Reason, Dictionary<string, decimal?> Values)>();
                foreach (var network in candidates)
                {
                    var evaluationNetwork = network;
                    string[] branchProofs = [];
                    if (assembleBoundBranches)
                    {
                        var assembled = SecDebtBalanceBranches.Build(network, networks);
                        if (assembled is null)
                        {
                            status = "MissingOrAmbiguousBoundBalanceSheetBranch";
                            continue;
                        }
                        evaluationNetwork = assembled.Value.Network;
                        branchProofs = assembled.Value.Proofs;
                    }
                    var candidateValues = new Dictionary<string, decimal?>(values, StringComparer.Ordinal);
                    (decimal? Debt, string[] Components, string Reason) result;
                    try
                    {
                        result = Evaluate(evaluationNetwork, candidateValues, radii, nonNumeric,
                            source?.InstanceXml is not null ? networks : [], source, cik, key.End);
                    }
                    catch (OverflowException)
                    {
                        result = (null, [], "UnsupportedCalculationArithmetic");
                    }
                    status = result.Reason;
                    if (result.Debt.HasValue)
                    {
                        var proofReason = branchProofs.Length == 0 ? result.Reason : result.Reason + ";" + string.Join(';', branchProofs);
                        accepted.Add((network.Role, result.Components, result.Debt.Value, proofReason, candidateValues));
                    }
                }
                if (accepted.Count > 0 && accepted.Select(value => value.Debt).Distinct().Count() == 1
                    && accepted.Select(value => string.Join('|', value.Components)).Distinct().Count() == 1
                    && accepted.Count == candidates.Length)
                {
                    var selected = accepted.OrderBy(value => value.Role, StringComparer.Ordinal).First();
                    (role, components, debt, reason) = (selected.Role, selected.Components, selected.Debt, selected.Reason);
                    values = selected.Values;
                    status = "Qualified";
                    if (source?.InstanceXml is not null && components.Append(Assets).Any(concept =>
                        group.Value.TryGetValue(concept, out var captured) && (!captured.HasValue
                            || !values.GetValueOrDefault(concept).HasValue
                            || Math.Abs(captured.Value - values[concept]!.Value) > radii.GetValueOrDefault(concept))))
                    {
                        debt = null;
                        status = "CompanyFactsAndInstanceConflict";
                    }
                }
                else if (accepted.Count > 0)
                {
                    status = "AmbiguousBalanceSheetNetworks";
                }
            }
            var hash = MlContentIdentity.Compute(new
            {
                Policy,
                cik,
                key.End,
                key.Accession,
                companyFactsHash,
                calculationHash = source?.Sha256,
                instanceHash = source?.InstanceSha256,
                status,
                reason = debt.HasValue ? reason : status,
                role,
                components,
                debt
            });
            if (debt.HasValue && reason.Contains("SupplementalInlineDebtTable:", StringComparison.Ordinal))
            {
                hash = MlContentIdentity.Compute(new
                {
                    baseQualificationHash = hash,
                    inlineHtmlHash = source!.HtmlSha256
                });
                if (source.HtmlObservedAt > firstObserved)
                {
                    firstObserved = source.HtmlObservedAt.Value;
                }
            }
            resolutions.Add(new(cik, key.Accession, key.End, status, debt.HasValue ? reason : status, role, components, debt, available, firstObserved, hash));
        }
        return resolutions.ToArray();
    }

    private static (decimal? Debt, string[] Components, string Reason) Evaluate(SecDebtCalculationNetwork network,
        Dictionary<string, decimal?> values, Dictionary<string, decimal> radii, HashSet<string> nonNumeric,
        SecDebtCalculationNetwork[] supplementalNetworks, SecDebtCalculationSource? source, string cik, DateOnly end)
    {
        var selected = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var currentFound = false;
        var noncurrentFound = false;
        var unboundNonDebt = new SortedSet<string>(StringComparer.Ordinal);
        var supplementalProofs = new SortedSet<string>(StringComparer.Ordinal);
        string? failure = null;
        bool OmittedNonDebtLeaf(string concept) => !values.ContainsKey(concept)
            && (concept.StartsWith("us-gaap_", StringComparison.Ordinal) || nonNumeric.Contains(concept))
            && !network.Children.ContainsKey(concept) && !DebtConcepts.Contains(concept)
            && !concept.Contains("Debt", StringComparison.Ordinal) && !concept.Contains("Borrow", StringComparison.Ordinal)
            // These standard captions are not borrowing principal. An absent leaf
            // remains unbound; no zero or residual amount is inferred.
            && (!concept.Contains("Payable", StringComparison.Ordinal)
                || concept is "us-gaap_AccountsPayableRelatedPartiesCurrent" or "us-gaap_TaxesPayableCurrent"
                    or "us-gaap_InterestPayableCurrent")
            && !concept.Contains("Lease", StringComparison.Ordinal)
            && concept is not (Assets or Balance or Current or "us-gaap_Liabilities" or "us-gaap_LiabilitiesNoncurrent");
        bool Value(string concept, out decimal value)
        {
            value = values.GetValueOrDefault(concept) ?? 0;
            if (!values.TryGetValue(concept, out var amount) || !amount.HasValue)
            {
                failure = "MissingOrConflictingBalanceSheetFact:" + concept;
                return false;
            }
            return true;
        }
        bool Reconciles(string concept, decimal amount)
        {
            if (!network.Children.TryGetValue(concept, out var children))
            {
                return true;
            }
            decimal sum = 0;
            decimal radius = radii.GetValueOrDefault(concept);
            var fullyBound = true;
            foreach (var child in children)
            {
                if (OmittedNonDebtLeaf(child.Key))
                {
                    fullyBound = false;
                    unboundNonDebt.Add(child.Key);
                    continue;
                }
                if (!Value(child.Key, out var childAmount))
                {
                    return false;
                }
                sum += childAmount * child.Value;
                radius += Math.Abs(child.Value) * radii.GetValueOrDefault(child.Key);
            }
            // Never solve a residual for an unbound caption or for debt.
            if (fullyBound && sum != amount && Math.Abs(sum - amount) >= radius)
            {
                failure = "UnreconciledBalanceSheet:" + concept;
                return false;
            }
            return true;
        }
        bool HasLeaseDescendant(string concept, HashSet<string> path)
        {
            if (!path.Add(concept) || path.Count > 128)
            {
                return true;
            }
            return network.Children.TryGetValue(concept, out var children)
                && children.Keys.Any(child => child.Contains("Lease", StringComparison.Ordinal)
                    || HasLeaseDescendant(child, new HashSet<string>(path, StringComparer.Ordinal)));
        }
        bool Walk(string concept, bool inCurrent, decimal contribution, int depth = 0)
        {
            if (depth > 128)
            {
                failure = "UnsupportedCalculationDepth";
                return false;
            }
            if (OmittedNonDebtLeaf(concept))
            {
                return true;
            }
            if (!visited.Add(concept))
            {
                failure = "OverlappingOrCyclicBalanceSheetBranches:" + concept;
                return false;
            }
            if (!Value(concept, out var amount))
            {
                return false;
            }
            inCurrent |= concept == Current;
            if (DebtConcepts.Contains(concept) && !HasLeaseDescendant(concept, new HashSet<string>(StringComparer.Ordinal)))
            {
                if (!Reconciles(concept, amount))
                {
                    return false;
                }
                // LongTermNotesPayable explicitly excludes the current portion in the taxonomy definition.
                var isNoncurrent = concept.EndsWith("Noncurrent", StringComparison.Ordinal)
                    || concept == "us-gaap_LongTermNotesPayable";
                if (amount < 0 || contribution != 1 || inCurrent && isNoncurrent || !inCurrent && !isNoncurrent)
                {
                    failure = "UnqualifiedDebtScopeOrSign:" + concept;
                    return false;
                }
                selected.Add(concept);
                currentFound |= inCurrent;
                noncurrentFound |= !inCurrent;
                return true;
            }
            var decomposable = network.Children.ContainsKey(concept);
            if (!decomposable && (concept == "us-gaap_DebtCurrent"
                || concept.Contains("Debt", StringComparison.Ordinal) && concept.Contains("Lease", StringComparison.Ordinal))
                && SecDebtNotePartition.TryRead(concept, network, supplementalNetworks, DebtConcepts, values, radii,
                    out var borrowingChildren, out var supplementalProof))
            {
                supplementalProofs.Add(supplementalProof);
                return borrowingChildren.All(child => Walk(child, inCurrent, contribution, depth + 1));
            }
            if (!decomposable && (concept == "us-gaap_DebtCurrent"
                || concept.Contains("Debt", StringComparison.Ordinal) && concept.Contains("Lease", StringComparison.Ordinal))
                && SecDebtInlineTablePartition.TryRead(source, cik, end, concept, network, supplementalNetworks, DebtConcepts,
                    values, out var tableChildren, out var tableProof))
            {
                foreach (var child in tableChildren)
                {
                    values[child.Key] = child.Value;
                }
                supplementalProofs.Add(tableProof);
                return tableChildren.Keys.All(child => Walk(child, inCurrent, contribution, depth + 1));
            }
            if (concept == "us-gaap_DebtCurrent" && !decomposable)
            {
                failure = "MixedDebtAndLeaseScope:" + concept;
                return false;
            }
            if (concept.Contains("Lease", StringComparison.Ordinal) && !decomposable)
            {
                if (concept.Contains("Debt", StringComparison.Ordinal) || concept.Contains("Borrow", StringComparison.Ordinal))
                {
                    failure = "MixedDebtAndLeaseScope:" + concept;
                    return false;
                }
                return true;
            }
            if (!decomposable && (concept.Contains("Debt", StringComparison.Ordinal) || concept.Contains("Borrow", StringComparison.Ordinal)
                || concept.Contains("NotesPayable", StringComparison.Ordinal) || concept.Contains("LoansPayable", StringComparison.Ordinal)))
            {
                failure = "UnmappedDebtScope:" + concept;
                return false;
            }
            if (!decomposable && !concept.StartsWith("us-gaap_", StringComparison.Ordinal))
            {
                failure = "UnsupportedCustomLiability:" + concept;
                return false;
            }
            if (concept is "us-gaap_StockholdersEquity" or "us-gaap_StockholdersEquityIncludingPortionAttributableToNoncontrollingInterest"
                or "us-gaap_MinorityInterest" or "us-gaap_NoncontrollingInterestInConsolidatedEntity")
            {
                return true;
            }
            if (!network.Children.TryGetValue(concept, out var children))
            {
                return true;
            }
            if (!Reconciles(concept, amount))
            {
                return false;
            }
            return children.All(child => Walk(child.Key, inCurrent, contribution * child.Value, depth + 1));
        }
        if (!Value(Assets, out var assets) || !Value(Balance, out var balance) || assets <= 0
            || assets != balance && Math.Abs(assets - balance) >= radii.GetValueOrDefault(Assets) + radii.GetValueOrDefault(Balance))
        {
            return (null, [], failure ?? "UnreconciledAssetsAndLiabilities");
        }
        if (!Walk(Balance, false, 1))
        {
            return (null, [], failure ?? "UnqualifiedBalanceSheet");
        }
        if (!currentFound || !noncurrentFound)
        {
            return (null, [], "MissingExplicitCurrentOrNoncurrentDebtPartition");
        }
        bool Contains(string ancestor, string descendant, HashSet<string> path)
        {
            if (!path.Add(ancestor) || path.Count > 128)
            {
                return true;
            }
            if (!network.Children.TryGetValue(ancestor, out var children))
            {
                return false;
            }
            return children.Keys.Any(child => child == descendant || Contains(child, descendant, new HashSet<string>(path, StringComparer.Ordinal)));
        }
        if (selected.Any(parent => selected.Any(child => child != parent && Contains(parent, child, new HashSet<string>(StringComparer.Ordinal)))))
        {
            return (null, [], "OverlappingDebtAggregatesAndDescendants");
        }
        var reason = "QualifiedReportedDebtPartition";
        if (unboundNonDebt.Count > 0)
        {
            reason += ";UnboundNonDebt:" + string.Join(',', unboundNonDebt);
        }
        if (supplementalProofs.Count > 0)
        {
            reason += ";" + string.Join(';', supplementalProofs);
        }
        return (selected.Sum(concept => values[concept]!.Value), selected.ToArray(), reason);
    }
}
