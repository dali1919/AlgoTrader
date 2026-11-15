namespace AlgoTrader.Fundamental.Sources;

internal static class SecDebtBalanceBranches
{
    private const string Balance = "us-gaap_LiabilitiesAndStockholdersEquity";
    private static readonly string[] StructuralParents =
    [
        "us-gaap_Liabilities", "us-gaap_LiabilitiesCurrent", "us-gaap_LiabilitiesNoncurrent"
    ];

    internal static (SecDebtCalculationNetwork Network, string[] Proofs)? Build(
        SecDebtCalculationNetwork root, SecDebtCalculationNetwork[] networks)
    {
        var children = new Dictionary<string, Dictionary<string, decimal>>(root.Children, StringComparer.Ordinal);
        var proofs = new SortedSet<string>(StringComparer.Ordinal);
        var arcrole = root.Role[(root.Role.LastIndexOf('|') + 1)..];
        bool Reachable(string target)
        {
            var pending = new Stack<string>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            pending.Push(Balance);
            while (pending.Count > 0 && visited.Count <= 128)
            {
                var current = pending.Pop();
                if (current == target)
                {
                    return true;
                }
                if (visited.Add(current) && children.TryGetValue(current, out var edges))
                {
                    foreach (var child in edges.Keys)
                    {
                        pending.Push(child);
                    }
                }
            }
            return false;
        }
        foreach (var _ in StructuralParents)
        {
            foreach (var parent in StructuralParents.Where(parent => !children.ContainsKey(parent) && Reachable(parent)))
            {
                var alternatives = networks.Where(network => network.Role.EndsWith("|" + arcrole, StringComparison.Ordinal)
                    && network.Children.ContainsKey(parent)).ToArray();
                if (alternatives.Length == 0)
                {
                    return null;
                }
                var definition = alternatives[0].Children[parent];
                if (alternatives.Any(network => network.Children[parent].Count != definition.Count
                    || definition.Any(edge => !network.Children[parent].TryGetValue(edge.Key, out var weight) || weight != edge.Value)))
                {
                    return null;
                }
                children.Add(parent, definition);
                proofs.Add("SupplementalBalanceSheetBranch:" + parent + ":" + string.Join(',', alternatives.Select(network => network.Role).Order(StringComparer.Ordinal)));
            }
        }
        if (proofs.Count == 0)
        {
            proofs.Add("BoundConsolidatedAssetsWithoutCalculationRollup");
        }
        return (new SecDebtCalculationNetwork(root.Role, children), proofs.ToArray());
    }
}
