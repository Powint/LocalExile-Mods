using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace DivCardTrader.Client;

/// <summary>
/// Owns client-side recognition of the visible personal stash surface.
/// The surface is tab-agnostic; Divination eligibility is reported separately so the
/// button can remain available on personal tabs without enabling Lilly actions there.
/// </summary>
internal static class StashDctComponent
{
    internal static bool TryGetPersonalStashPanel(
        IClientContext context,
        StashTabInfo? activeTab,
        bool preserveStashForLilly,
        out IUiControl? stashPanel,
        out UiRect stashRect,
        out bool divinationTabActive)
    {
        stashPanel = null;
        stashRect = default;
        divinationTabActive = activeTab is { IsGuild: false, Type: StashTabType.Divination } || preserveStashForLilly;

        bool foreignPanelOpen = false;
        try
        {
            var screens = context.Game.Screens;
            foreignPanelOpen = screens.IsPanelOpen(GamePanel.EscapeMenu)
                || screens.IsPanelOpen(GamePanel.Vendor)
                || screens.IsPanelOpen(GamePanel.VendorBuy)
                || screens.IsPanelOpen(GamePanel.VendorSell)
                || screens.IsPanelOpen(GamePanel.PlayerTrade)
                || screens.IsPanelOpen(GamePanel.TradeStash)
                || screens.IsPanelOpen(GamePanel.GuildStash)
                || screens.IsPanelOpen(GamePanel.TradeMarket)
                || screens.IsPanelOpen(GamePanel.CurrencyExchange)
                || (screens.IsPanelOpen(GamePanel.NpcDialogue) && !preserveStashForLilly);
        }
        catch
        {
            // Fail closed: an unreadable panel state must never be treated as a personal stash.
            return false;
        }

        bool personalStashContext = activeTab is { IsGuild: false };
        if (foreignPanelOpen || (!personalStashContext && !preserveStashForLilly))
            return false;
        // Lilly preservation may relax the NPC-dialogue exclusion, but it must never
        // manufacture an open stash state. QOL and Expanded Currencies both require the
        // live stash panel itself to remain visible before showing stash controls.

        try
        {
            IUiControl? candidate = context.Game.Screens.GetPanelControl(GamePanel.Stash);
            if (candidate is null || candidate.NativeHandle == 0 || !candidate.Visible
                || IsForeignStashPanel(candidate)) return false;

            UiRect rect = candidate.Rect;
            if (rect.Width <= 100f || rect.Height <= 100f) return false;

            stashPanel = candidate;
            stashRect = rect;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsForeignStashPanel(IUiControl panel)
    {
        static bool HasForeignMarker(string? value) => !string.IsNullOrEmpty(value)
            && (value.Contains("Trade", StringComparison.OrdinalIgnoreCase)
                || value.Contains("Vendor", StringComparison.OrdinalIgnoreCase)
                || value.Contains("Merchant", StringComparison.OrdinalIgnoreCase)
                || value.Contains("Guild", StringComparison.OrdinalIgnoreCase)
                || value.Contains("Market", StringComparison.OrdinalIgnoreCase));
        try
        {
            return HasForeignMarker(panel.ControlType) || HasForeignMarker(panel.Id) || HasForeignMarker(panel.Path);
        }
        catch
        {
            return true;
        }
    }
}
