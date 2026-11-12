namespace AlgoTrader.Fundamental.Sources;

internal static class SecDebtNotePartition
{
    internal static bool TryRead(string concept, SecDebtCalculationNetwork balance,
        SecDebtCalculationNetwork[] networks, IReadOnlySet<string> borrowingConcepts,
        Dictionary<string, decimal?> values, Dictionary<string, decimal> radii,
        out string[] children, out string proof)
    {
        children = [];
        proof = string.Empty;
        var arcrole = balance.Role[(balance.Role.LastIndexOf('|') + 1)..];
        var candidates = networks.Where(network => network.Role.EndsWith("|" + arcrole, StringComparison.Ordinal)
            && network.Children.ContainsKey(concept)).ToArray();
        if (candidates.Length == 0 || !values.TryGetValue(concept, out var parent) || !parent.HasValue || parent < 0)
        {
            return false;
        }
        var partition = candidates[0].Children[concept];
        if (partition.Count < 2 || candidates.Any(network => network.Children[concept].Count != partition.Count
            || partition.Any(child => !network.Children[concept].TryGetValue(child.Key, out var weight) || weight != child.Value)))
        {
            return false;
        }
        decimal sum = 0;
        var radius = radii.GetValueOrDefault(concept);
        foreach (var child in partition)
        {
            // Cross-role supplementation is bounded to explicit, standard borrowing leaves.
            // Lease aggregates, custom concepts, netting and nested note arithmetic stay blocked.
            if (child.Value != 1 || !borrowingConcepts.Contains(child.Key)
                || candidates.Any(network => network.Children.ContainsKey(child.Key))
                || !values.TryGetValue(child.Key, out var amount) || !amount.HasValue || amount < 0)
            {
                return false;
            }
            sum += amount.Value;
            radius += radii.GetValueOrDefault(child.Key);
        }
        if (sum != parent.Value && Math.Abs(sum - parent.Value) >= radius)
        {
            return false;
        }
        children = partition.Keys.Order(StringComparer.Ordinal).ToArray();
        proof = "SupplementalDebtCalculation:" + concept + ":" + string.Join(',', candidates.Select(network => network.Role).Order(StringComparer.Ordinal));
        return true;
    }
}
