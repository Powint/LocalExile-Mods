using GameServer.Core;
using GameServer.Core.Protocol.Instance;

/// <summary>
/// Server-only reward destination selection for DivCardTrader. This class has no client UI,
/// Lilly-window, card-scan, or trade-state responsibilities.
/// </summary>
internal enum RewardRouteResult
{
    Stored,
    NoDestination,
    NotApplicable
}

internal sealed class DivCardRewardRouter(string fallbackStashTabKeyword)
{
    private readonly string _fallbackStashTabKeyword = (fallbackStashTabKeyword ?? string.Empty).Trim();

    private static bool IsBasicDumpTab(string type) =>
        string.Equals(type, "NormalStash", StringComparison.Ordinal)
        || string.Equals(type, "PremiumStash", StringComparison.Ordinal)
        || string.Equals(type, "QuadStash", StringComparison.Ordinal);

    private List<int> FindFallbackStashTabs(AccountStash stash)
    {
        var matches = new List<int>();
        if (string.IsNullOrWhiteSpace(_fallbackStashTabKeyword)) return matches;

        for (int tab = 0; tab < stash.Count; tab++)
        {
            if (!stash.IsShownTab(tab)) continue;
            string name = stash.NameOf(tab);
            if (name.Contains(_fallbackStashTabKeyword, StringComparison.OrdinalIgnoreCase))
                matches.Add(tab);
        }
        return matches;
    }

    /// <summary>
    /// Attempts the existing route sequence without changing card redemption: currency tabs,
    /// specialized tabs, then keyword fallback tabs. Returns Stored when the reward leaves the Divination inventory row, NoDestination when
    /// all eligible tabs refuse it, and NotApplicable for a guild/trade stash context.
    /// </summary>
    internal async Task<RewardRouteResult> TryRouteRewardAsync(Player player, PlayerInventories items, uint rewardId, bool isStackableCurrency)
    {
        AccountStash stash = Game.PersonalStashOf(player);
        if (stash.IsGuild || stash.IsTrade) return RewardRouteResult.NotApplicable;

        InventoryItem? reward = items.Items(InstanceDivination.InventoryRow).FirstOrDefault(i => i.Id == rewardId);
        if (reward is null) return RewardRouteResult.Stored;

        if (isStackableCurrency)
        {
            for (int tab = 0; tab < stash.Count; tab++)
            {
                if (!stash.IsShownTab(tab) || !string.Equals(stash.TypeOf(tab), "CurrencyStash", StringComparison.Ordinal)) continue;
                await Game.CtrlClickToStash(player, tab, rewardId, "DivCardTrader: route Lilly currency reward to Currency tab");
                reward = items.Items(InstanceDivination.InventoryRow).FirstOrDefault(i => i.Id == rewardId);
                if (reward is null) return RewardRouteResult.Stored;
            }
        }

        // Keyword destinations are reserved for the final fallback phase.
        List<int> fallbackTabs = FindFallbackStashTabs(stash);
        var fallbackTabSet = fallbackTabs.ToHashSet();

        for (int tab = 0; tab < stash.Count; tab++)
        {
            if (!stash.IsShownTab(tab) || fallbackTabSet.Contains(tab)) continue;
            string type = stash.TypeOf(tab);
            if (IsBasicDumpTab(type) || string.Equals(type, "CurrencyStash", StringComparison.Ordinal)) continue;
            await Game.CtrlClickToStash(player, tab, rewardId, "DivCardTrader: automatic affinity routing to specialized stash tab");
            reward = items.Items(InstanceDivination.InventoryRow).FirstOrDefault(i => i.Id == rewardId);
            if (reward is null) return RewardRouteResult.Stored;
        }

        foreach (int targetTab in fallbackTabs)
        {
            reward = items.Items(InstanceDivination.InventoryRow).FirstOrDefault(i => i.Id == rewardId);
            if (reward is null) return RewardRouteResult.Stored;
            await Game.CtrlClickToStash(player, targetTab, rewardId,
                "DivCardTrader: route Lilly reward to keyword-matched fallback stash tab");
            reward = items.Items(InstanceDivination.InventoryRow).FirstOrDefault(i => i.Id == rewardId);
            if (reward is null) return RewardRouteResult.Stored;
        }

        return RewardRouteResult.NoDestination;
    }
}
