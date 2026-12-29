#nullable enable
using System.Collections.Concurrent;
using System.Buffers.Binary;
using DivCardTrader.Shared;
using GameServer.Core;
using GameServer.Core.Protocol.Instance;
using GameServer.Modding;
using LocalExile.Client.Sdk.Extend;
using LocalExile.Client.ServerBridge;

/// <summary>
/// Server side of DivCardTrader. It opens Lilly's native Divination Card Trade window,
/// automatically places complete Divination Card stacks into Lilly's native window, invokes the
/// authoritative Core turn-in handler, and routes the resulting rewards into the account stash.
/// </summary>
public sealed record DivCardTraderSettings(string FallbackStashTabKeyword);

public sealed class DivCardTraderServer : IMod, IDisposable
{
    private const string DivinationModuleWindow = "Vendors.Divination";
    private const string LillyNpcId = "Metadata/NPC/Epilogue/LillyHideout";
    private const byte DivinationInventoryRow = InstanceDivination.InventoryRow;
    // Faster follow-up scans without returning to a full stash scan every AreaTick frame.
    private const long CardScanIntervalMs = 750;
    // Inventory updates arrive asynchronously after TakeFromStash. Six checks with
    // five 10 ms delays cap the scheduled confirmation window at 50 ms.
    private const int StashPickupPollAttempts = 6;
    private const int StashPickupPollIntervalMs = 10;

    private sealed record SyntheticDialogue(
        Player Player,
        string ConnectionId,
        uint ObjectId,
        SpawnedNpc Npc);

    private LocalExileGatewayHost? _gatewayHost;
    private IDisposable? _toggleSubscription;
    private IDisposable? _closingSubscription;
    private IDisposable? _autoDepositSubscription;
    private IDisposable? _tradeControlSubscription;
    private readonly ConcurrentDictionary<uint, byte> _depositBusy = new();
    private readonly ConcurrentDictionary<uint, long> _lastCardScanAt = new();
    private string _fallbackStashTabKeyword = string.Empty;
    private DivCardRewardRouter? _rewardRouter;
    private readonly ConcurrentDictionary<uint, byte> _depositPaused = new();
    private readonly ConcurrentDictionary<uint, string> _tradeStates = new();
    private readonly ConcurrentDictionary<uint, (uint ItemId, uint TypeHash, ushort StackSize)> _turnInAttempts = new();
    private readonly ConcurrentDictionary<string, SyntheticDialogue> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, uint> _lastSyntheticIds = new(StringComparer.Ordinal);
    private bool _disposed;

    public void Load(IModContext mod)
    {
        ArgumentNullException.ThrowIfNull(mod);
        _disposed = false;
        DivCardTraderSettings settings = mod.Settings<DivCardTraderSettings>();
        _fallbackStashTabKeyword = (settings.FallbackStashTabKeyword ?? string.Empty).Trim();
        _rewardRouter = new DivCardRewardRouter(_fallbackStashTabKeyword);

        // Stash access remains inside the existing AreaTick reward-routing workflow.
        _gatewayHost = LocalExileGatewayHost.Create(mod, builder => builder
            .WithBridgeOptions(new ClientBridgeOptions
            {
                ServerVersion = "LocalExile-3.29.3d",
                HostRulesetId = IRulesetRegistry.DefaultHostChannelRulesetId,
                DefaultChannel = DivCardTraderProtocol.ChannelName,
            })
            .WithBus(
                attach: true,
                onDispatchError: (owner, ex) => mod.Log($"[DivCardTrader] Gateway bridge '{owner}' failed: {ex}"))
            .OnPlayerLeaving((ctx, reason) =>
            {
                if (ctx.Player is Player player && (player.Closed || player.LeavingArea))
                {
                    _sessions.TryRemove(ctx.ConnectionId, out _);
                    _lastSyntheticIds.TryRemove(ctx.ConnectionId, out _);
                    _turnInAttempts.TryRemove(player.Id, out _);
                    _lastCardScanAt.TryRemove(player.Id, out _);
                    _tradeStates.TryRemove(player.Id, out _);
                    if (player.Closed)
                    {
                        _depositPaused.TryRemove(player.Id, out _);
                    }
                }
                return Task.CompletedTask;
            }));

        _toggleSubscription = _gatewayHost.Bridge.On<DivCardTraderToggleRequest>(
            DivCardTraderProtocol.ChannelName,
            async (session, _, cancellationToken) =>
            {
                if (!session.HasClientMod(DivCardTraderProtocol.ModId))
                    return;

                if (_gatewayHost is null || !_gatewayHost.TryGetPlayer(session.ConnectionId, out object? raw)
                    || raw is not Player player || player.Closed)
                {
                    await ReplyAsync(session.ConnectionId, false, "DivCardTrader could not find the active game player.", cancellationToken);
                    return;
                }

                await ToggleLillyAsync(player, session.ConnectionId, cancellationToken);
            });

        _closingSubscription = GameEvents.NpcDialogueClosing.Add(mod.Manifest.Id, OnNpcDialogueClosingAsync);
        _autoDepositSubscription = GameEvents.AreaTick.Add(mod.Manifest.Id, GameEvents.Always((player, _) => AutoDepositRewardAsync(player)));

        _tradeControlSubscription = _gatewayHost.Bridge.On<DivCardTraderTradeControlRequest>(
            DivCardTraderProtocol.ChannelName,
            async (session, request, cancellationToken) =>
            {
                if (!session.HasClientMod(DivCardTraderProtocol.ModId) || _gatewayHost is null
                    || !_gatewayHost.TryGetPlayer(session.ConnectionId, out object? raw) || raw is not Player player)
                    return;
                await HandleTradeControlAsync(player, session.ConnectionId, request.Start, cancellationToken);
            });

        mod.Log($"DivCardTrader 0.2.74 loaded: reward fallback targets personal stash tabs containing keyword '{(_fallbackStashTabKeyword.Length == 0 ? "(not configured)" : _fallbackStashTabKeyword)}'.");
    }

    /// <summary>
    /// Lilly's Core handler replaces the completed card stack in inventory row 27 with its reward.
    /// Route currency through Currency tabs first, then try specialized affinity tabs,
    /// and finally use the keyword-matched personal stash tabs configured in Waypoint settings.
    /// </summary>
    private async Task AutoDepositRewardAsync(Player player)
    {
        if (player.Closed || player.LeavingArea || player.PlayerLife == 0
            || player.GuildStashOpen || player.TradeStashOpen
            || !string.Equals(player.ModuleWindow, DivinationModuleWindow, StringComparison.Ordinal)
            || !_tradeStates.TryGetValue(player.Id, out string? state) || state != "Running"
            || _depositPaused.ContainsKey(player.Id))
            return;

        if (!_depositBusy.TryAdd(player.Id, 0)) return;
        try
        {
            if (player.Closed || player.LeavingArea || player.PlayerLife == 0
                || player.GuildStashOpen || player.TradeStashOpen
                || !string.Equals(player.ModuleWindow, DivinationModuleWindow, StringComparison.Ordinal)
                || !_tradeStates.TryGetValue(player.Id, out string? activeTradeState) || activeTradeState != "Running"
                || _depositPaused.ContainsKey(player.Id)) return;

            var items = Game.ItemsOf(player);
            InventoryItem? reward = items.Items(DivinationInventoryRow).FirstOrDefault();

            // If Lilly's slot is empty, move the first genuinely full card stack from the normal or expanded inventory.
            // The Core Move handler performs the authoritative validation and emits the native inventory update.
            if (reward is null)
            {
                await TryMoveFullCardStackToWindowAsync(player, items);
                reward = items.Items(DivinationInventoryRow).FirstOrDefault();
                if (reward is null) return;
            }

            var itemType = Game.ItemsFor(player).ByHash(reward.Item.TypeHash);
            if (itemType?.Class == "DivinationCard")
            {
                // Match the game's own full-stack rule. TurnInLocked performs the additional reward-table checks.
                if (itemType.MaxStack <= 0 || reward.Item.StackSize != itemType.MaxStack) return;

                var attempt = (reward.Id, reward.Item.TypeHash, reward.Item.StackSize);
                if (_turnInAttempts.TryGetValue(player.Id, out var previousAttempt) && previousAttempt == attempt)
                    return;
                _turnInAttempts[player.Id] = attempt;

                Item originalCard = reward.Item;
                bool handled = await GameEvents.AnyPacket(
                    player,
                    InstanceDivination.TurnInId,
                    CreateTurnInPacket());
                InventoryItem? exchanged = items.Items(DivinationInventoryRow).FirstOrDefault(i => i.Id == reward.Id);

                // AnyPacket reports that the packet was consumed, even when Core refuses an invalid reward.
                // Only continue when Core actually replaced the card with its generated reward.
                if (!handled || exchanged is null || Equals(exchanged.Item, originalCard)) return;
                _turnInAttempts.TryRemove(player.Id, out _);
                reward = exchanged;
                itemType = Game.ItemsFor(player).ByHash(reward.Item.TypeHash);
            }
            else
            {
                _turnInAttempts.TryRemove(player.Id, out _);
            }

            uint rewardId = reward.Id;
            RewardRouteResult routeResult = _rewardRouter is null
                ? RewardRouteResult.NotApplicable
                : await _rewardRouter.TryRouteRewardAsync(player, items, rewardId, itemType?.Class == "StackableCurrency");
            if (routeResult is RewardRouteResult.Stored or RewardRouteResult.NotApplicable) return;

            _depositPaused.TryAdd(player.Id, 0);
            _tradeStates[player.Id] = "Paused";
            await NotifyTradeStateAsync(player, "Paused",
                "Stashes are full.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[DivCardTrader] Automatic card redemption/reward deposit failed safely: {ex.GetType().Name}: {ex.Message}");
            _depositPaused.TryAdd(player.Id, 0);
            _tradeStates[player.Id] = "Error";
            await NotifyTradeStateAsync(player, "Error", "Automatic redemption or reward routing stopped after an error. Check the Gateway log before restarting.");
        }
        finally
        {
            _depositBusy.TryRemove(player.Id, out _);
            if (_tradeStates.TryGetValue(player.Id, out string? finalState) && finalState == "Stopping")
            {
                _tradeStates[player.Id] = "Stopped";
                await NotifyTradeStateAsync(player, "Stopped", "Stopped. The current card redemption and reward transfer are complete; no further stacks will be redeemed.");
            }
        }
    }

    private async Task TryMoveFullCardStackToWindowAsync(Player player, PlayerInventories items)
    {
        if (items.Items(DivinationInventoryRow).Count != 0) return;

        var catalog = Game.ItemsFor(player);

        // First move a complete card stack that is already carried into Lilly's native slot.
        // This prevents a second stash stack from being withdrawn while the previous one waits in inventory.
        foreach (bool expanded in new[] { false, true })
        {
            if (expanded && !Game.ExpandedInventoryGranted(player)) continue;
            byte sourceRow = expanded ? PlayerInventories.ExpandedInventory : PlayerInventories.MainInventory;
            foreach (InventoryItem candidate in items.Items(sourceRow).ToArray())
            {
                var type = catalog.ByHash(candidate.Item.TypeHash);
                if (type?.Class != "DivinationCard" || type.MaxStack <= 0
                    || candidate.Item.StackSize != type.MaxStack)
                    continue;

                Console.WriteLine($"[DivCardTrader] Auto-move carried card: player={player.Id}, item={candidate.Id}, stack={candidate.Item.StackSize}/{type.MaxStack}, expanded={expanded}.");
                bool handled = await GameEvents.AnyPacket(
                    player,
                    InstanceDivination.MoveId,
                    CreateMovePacket(candidate.Id, expanded));
                if (handled && items.Items(DivinationInventoryRow).Any(i => i.Id == candidate.Id))
                    return;
            }
        }

        // A full stash scan can cover thousands of items. AreaTick runs every frame, so
        // rate-limit the no-result path while allowing a faster retry cadence than the previous 1,500 ms interval.
        long now = Environment.TickCount64;
        long last = _lastCardScanAt.GetOrAdd(player.Id, 0);
        if (now - last < CardScanIntervalMs) return;
        _lastCardScanAt[player.Id] = now;

        // AccountStash holds the authoritative saved contents; a tab only needs to be sent
        // before TakeFromStash can perform the normal transfer transaction.
        AccountStash stash = Game.PersonalStashOf(player);

        for (int tab = 0; tab < stash.Count; tab++)
        {
            if (!stash.IsShownTab(tab)) continue;

            var tabItems = stash.Inventory(tab).Items;
            foreach (InventoryItem candidate in tabItems.ToArray())
            {
                var type = catalog.ByHash(candidate.Item.TypeHash);
                if (type?.Class != "DivinationCard") continue;

                // Divination stash tabs store an aggregate count per card type (for example 948 cards),
                // not one ordinary inventory stack. A stash withdrawal with all:false deliberately takes
                // at most one normal stack (the resolved inventory limit). Therefore the stash-side test is
                // >= MaxStack; equality here incorrectly skipped every aggregate stack larger than MaxStack.
                if (type.MaxStack <= 0 || candidate.Item.StackSize < type.MaxStack)
                    continue;

                // Register/load exactly the tab containing the card, without changing the remembered/selected tab.
                // SendStashTab is the server's normal 0xc0 + 0xc8 path and supports a closed panel explicitly.
                if (!Game.HasTabSent(player, stash, tab))
                    await Game.SendStashTab(player, (ushort)tab, InstanceStash.Personal,
                        allowWhenPanelClosed: true, rememberTab: false);

                await Game.TakeFromStash(player, tab, candidate.Id, all: false);

                InventoryItem? picked = null;
                bool movedToExpanded = false;
                // Check immediately, then wait in 10 ms slices. Six checks with five
                // delays cap the scheduled confirmation window at 50 ms. A timeout
                // never issues another withdrawal here: the next AreaTick re-evaluates
                // the authoritative inventory before any further stash transfer.
                for (int attempt = 0; attempt < StashPickupPollAttempts; attempt++)
                {
                    picked = items.Items(PlayerInventories.MainInventory)
                        .FirstOrDefault(i => i.Item.TypeHash == candidate.Item.TypeHash && i.Item.StackSize == type.MaxStack);
                    if (picked is not null) break;

                    if (Game.ExpandedInventoryGranted(player))
                    {
                        picked = items.Items(PlayerInventories.ExpandedInventory)
                            .FirstOrDefault(i => i.Item.TypeHash == candidate.Item.TypeHash && i.Item.StackSize == type.MaxStack);
                        if (picked is not null)
                        {
                            movedToExpanded = true;
                            break;
                        }
                    }
                    if (attempt + 1 < StashPickupPollAttempts)
                        await Task.Delay(StashPickupPollIntervalMs);
                }

                Console.WriteLine($"[DivCardTrader] Auto-pick result: player={player.Id}, tab={tab}, sourceItem={candidate.Id}, pickedItem={picked?.Id.ToString() ?? "none"}, pickedStack={picked?.Item.StackSize.ToString() ?? "0"}/{type.MaxStack}, expanded={movedToExpanded}.");
                if (picked is null)
                {
                    // Do not withdraw a second stack in the same pass. The next AreaTick
                    // first rechecks carried inventory and can safely pick up this stack.
                    return;
                }

                // Move exactly one ordinary full stack into Lilly's native window; Core remains authoritative.
                bool moveHandled = await GameEvents.AnyPacket(
                    player,
                    InstanceDivination.MoveId,
                    CreateMovePacket(picked.Id, movedToExpanded));
                bool inLillySlot = items.Items(DivinationInventoryRow).Any(i => i.Id == picked.Id);
                Console.WriteLine($"[DivCardTrader] Lilly slot result: player={player.Id}, item={picked.Id}, handled={moveHandled}, inSlot={inLillySlot}.");
                if (moveHandled && inLillySlot) return;

                // The card remains safely in carried inventory if Core rejected the UI move; the next tick retries it.
                return;
            }
        }

    }

    private static byte[] CreateMovePacket(uint itemId, bool expanded)
    {
        byte[] packet = new byte[InstanceDivination.MoveLength];
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(0, 2), InstanceDivination.MoveId);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(2, 4), itemId);
        packet[6] = expanded ? (byte)1 : (byte)0;
        packet[7] = 1; // IntoWindow
        return packet;
    }

    private static byte[] CreateTurnInPacket()
    {
        byte[] packet = new byte[InstanceDivination.TurnInLength];
        BinaryPrimitives.WriteUInt16BigEndian(packet, InstanceDivination.TurnInId);
        return packet;
    }

    private async Task HandleTradeControlAsync(Player player, string connectionId, bool start, CancellationToken cancellationToken)
    {
        if (start)
        {
            if (player.Closed || player.LeavingArea || player.PlayerLife == 0 || !player.StashOpen
                || player.GuildStashOpen || player.TradeStashOpen
                || !string.Equals(player.ModuleWindow, DivinationModuleWindow, StringComparison.Ordinal))
            {
                await SendTradeStateAsync(connectionId, "Stopped", "Open your personal stash and Lilly's Divination Card Trade window before starting.", cancellationToken);
                return;
            }
            _depositPaused.TryRemove(player.Id, out _);
            _tradeStates[player.Id] = "Running";
            await SendTradeStateAsync(connectionId, "Running", "Started. Automatic redemption of complete Divination Card stacks and reward routing are active. Incomplete stacks remain untouched.", cancellationToken);
            return;
        }

        if (!_tradeStates.TryGetValue(player.Id, out string? current) || current is "Idle" or "Stopped")
        {
            _tradeStates[player.Id] = "Stopped";
            await SendTradeStateAsync(connectionId, "Stopped", "Already stopped. No reward routing is active.", cancellationToken);
            return;
        }
        _tradeStates[player.Id] = "Stopping";
        if (_depositBusy.ContainsKey(player.Id))
        {
            await SendTradeStateAsync(connectionId, "Stopping", "Stopping after the current card redemption and reward transfer finish.", cancellationToken);
        }
        else
        {
            _tradeStates[player.Id] = "Stopped";
            await SendTradeStateAsync(connectionId, "Stopped", "Stopped. No further card stacks will be redeemed or rewards routed.", cancellationToken);
        }
    }

    private async Task SendTradeStateAsync(string connectionId, string state, string message, CancellationToken cancellationToken)
    {
        if (_gatewayHost is null || _disposed) return;
        await _gatewayHost.Bridge.TrySendAsync(connectionId, DivCardTraderProtocol.ChannelName,
            new DivCardTraderTradeControlStatus(state, message), cancellationToken: cancellationToken);
    }

    private async Task NotifyTradeStateAsync(Player player, string state, string message)
    {
        try
        {
            string connectionId = $"{player.Connection.Remote}#{player.Id}";
            await SendTradeStateAsync(connectionId, state, message, CancellationToken.None);
        }
        catch { }
    }

    private async Task NotifyDepositFailureAsync(Player player, string message)
    {
        try
        {
            string connectionId = $"{player.Connection.Remote}#{player.Id}";
            if (_gatewayHost is not null)
                await _gatewayHost.Bridge.TrySendAsync(connectionId, DivCardTraderProtocol.ChannelName,
                    new DivCardTraderStatus(true, message));
        }
        catch { }
    }

    private async Task ToggleLillyAsync(Player player, string connectionId, CancellationToken cancellationToken)
    {
        if (_sessions.TryGetValue(connectionId, out SyntheticDialogue? active)
            && IsCurrentDialogue(active))
        {
            await CloseLillyAsync(active, cancellationToken);
            await ReplyAsync(connectionId, false, "Lilly's Card Trade window closed.", cancellationToken);
            return;
        }

        _sessions.TryRemove(connectionId, out _);
        CleanupPreviousSyntheticEntry(player, connectionId);

        if (!CanOpen(player, out string refusal))
        {
            await ReplyAsync(connectionId, false, refusal, cancellationToken);
            return;
        }

        NpcCatalog.Npc? lilly = Game.Npcs.Find(LillyNpcId);
        if (lilly is null)
        {
            await ReplyAsync(connectionId, false, "LocalExile could not resolve Lilly Roth in its NPC catalog.", cancellationToken);
            return;
        }

        NpcCatalog.Talk? tradeTalk = Game.Npcs.TalksOf(lilly)
            .FirstOrDefault(t => string.Equals(t.Category, "TradeDivinationCards", StringComparison.Ordinal));
        if (tradeTalk is null)
        {
            await ReplyAsync(connectionId, false, "Lilly's TradeDivinationCards dialogue option was not found in the NPC catalog.", cancellationToken);
            return;
        }

        SyntheticDialogue synthetic;
        lock (player.Npcs)
        {
            if (!CanOpenLocked(player, out refusal))
            {
                synthetic = null!;
            }
            else
            {
                uint objectId = AllocateSyntheticObjectId(player);
                double areaTime = Game.AreaTime(player);
                (int x, int y) = player.Walk.Position(areaTime);
                var npc = new SpawnedNpc(lilly, x, y);
                player.Npcs.Add(objectId, npc);
                player.TalkingTo = objectId;
                synthetic = new SyntheticDialogue(player, connectionId, objectId, npc);
                _lastSyntheticIds[connectionId] = objectId;
                _sessions[connectionId] = synthetic;
            }
        }

        if (synthetic is null)
        {
            await ReplyAsync(connectionId, false, refusal, cancellationToken);
            return;
        }

        try
        {
            var option = new NpcOption(
                player,
                lilly.Name,
                tradeTalk.Category,
                tradeTalk.Option,
                tradeTalk.Script,
                tradeTalk.TextAudio.Count > 0,
                tradeTalk.Index,
                tradeTalk.Row,
                tradeTalk.OpensGuildHideouts,
                tradeTalk.RewardOffer);

            bool handled = await GameEvents.AnyNpcOption(option);
            bool opened;
            lock (player.Npcs)
            {
                opened = IsCurrentDialogueLocked(synthetic)
                    && player.NpcWindowOpen
                    && string.Equals(player.ModuleWindow, DivinationModuleWindow, StringComparison.Ordinal);
            }

            if (handled && opened)
            {
                await ReplyAsync(connectionId, true, "Lilly's native Card Trade window is open. No cards were moved.", cancellationToken);
                return;
            }

            await RollBackSyntheticDialogueAsync(synthetic);
            await ReplyAsync(connectionId, false, "LocalExile did not open Lilly's native Card Trade window. Check the Gateway log for the DivinationFeature handler.", cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollBackSyntheticDialogueAsync(synthetic);
            throw;
        }
        catch (Exception ex)
        {
            await RollBackSyntheticDialogueAsync(synthetic);
            await ReplyAsync(connectionId, false, $"Lilly Card Trade failed: {ex.GetType().Name}: {ex.Message}", cancellationToken);
        }
    }

    private static bool CanOpen(Player player, out string refusal)
    {
        lock (player.Npcs) return CanOpenLocked(player, out refusal);
    }

    private static bool CanOpenLocked(Player player, out string refusal)
    {
        refusal = string.Empty;
        if (player.Closed || player.LeavingArea || player.PendingTransfer is not null || player.PlayerLife == 0)
            refusal = "You must be alive and in an active area to open Lilly's Card Trade.";
        else if (!player.StashOpen)
            refusal = "Please open your personal stash before using DivCardTrader.";
        else if (player.TalkingTo != 0 || player.InNpcTalk || player.NpcWindowOpen || player.NpcListReturn is not null
            || player.NpcRewardOffer is not null)
            refusal = "Close the current NPC dialogue or window before opening Lilly's Card Trade.";
        else if (player.Sale is not null || player.Shop is not null || player.Trade is not null)
            refusal = "Close the active trade or vendor window before opening Lilly's Card Trade.";
        else if (player.ModuleWindow is not null || player.BenchOpen || player.GuildStashOpen || player.TradeStashOpen)
            refusal = "Close the other active interface before opening Lilly's Card Trade.";
        return refusal.Length == 0;
    }

    private static uint AllocateSyntheticObjectId(Player player)
    {
        // Object ids at the top of the uint range are reserved only after checking the live NPC dictionary.
        uint candidate = uint.MaxValue;
        while (candidate != 0 && player.Npcs.ContainsKey(candidate)) candidate--;
        if (candidate == 0)
            throw new InvalidOperationException("No free synthetic NPC object id is available.");
        return candidate;
    }

    private void CleanupPreviousSyntheticEntry(Player player, string connectionId)
    {
        if (!_lastSyntheticIds.TryGetValue(connectionId, out uint previousId)) return;
        lock (player.Npcs)
        {
            // Never remove a speaker that is still the player's current dialogue.
            if (player.TalkingTo != previousId && player.Npcs.TryGetValue(previousId, out var previous))
                player.Npcs.Remove(previousId);
        }
        _lastSyntheticIds.TryRemove(connectionId, out _);
    }

    private static bool IsCurrentDialogue(SyntheticDialogue dialogue)
    {
        lock (dialogue.Player.Npcs) return IsCurrentDialogueLocked(dialogue);
    }

    private static bool IsCurrentDialogueLocked(SyntheticDialogue dialogue) =>
        !dialogue.Player.Closed
        && !dialogue.Player.LeavingArea
        && dialogue.Player.PlayerLife > 0
        && dialogue.Player.TalkingTo == dialogue.ObjectId
        && dialogue.Player.Npcs.TryGetValue(dialogue.ObjectId, out SpawnedNpc? current)
        && ReferenceEquals(current, dialogue.Npc);

    private async Task CloseLillyAsync(SyntheticDialogue dialogue, CancellationToken cancellationToken)
    {
        Player player = dialogue.Player;
        if (!IsCurrentDialogue(dialogue))
        {
            _sessions.TryRemove(dialogue.ConnectionId, out _);
            return;
        }

        await GameEvents.RunNpcDialogueClosing(player);
        if (IsCurrentDialogue(dialogue))
        {
            await Program.Send(
                player,
                InstanceNpcs.Talk(0),
                "DivCardTrader: close synthetic Lilly NPC dialogue",
                still: () => IsCurrentDialogue(dialogue));
        }

        lock (player.Npcs)
        {
            if (player.TalkingTo == dialogue.ObjectId)
            {
                if (player.Npcs.TryGetValue(dialogue.ObjectId, out SpawnedNpc? current)
                    && ReferenceEquals(current, dialogue.Npc))
                    player.Npcs.Remove(dialogue.ObjectId);
                Game.ClearNpcDialogueState(player);
            }
        }

        _sessions.TryRemove(dialogue.ConnectionId, out _);
        _lastSyntheticIds.TryRemove(dialogue.ConnectionId, out _);
    }

    private async Task RollBackSyntheticDialogueAsync(SyntheticDialogue dialogue)
    {
        try
        {
            if (IsCurrentDialogue(dialogue))
                await CloseLillyAsync(dialogue, CancellationToken.None);
            else
            {
                lock (dialogue.Player.Npcs)
                {
                    if (dialogue.Player.Npcs.TryGetValue(dialogue.ObjectId, out SpawnedNpc? current)
                        && ReferenceEquals(current, dialogue.Npc))
                        dialogue.Player.Npcs.Remove(dialogue.ObjectId);
                }
                _sessions.TryRemove(dialogue.ConnectionId, out _);
                _lastSyntheticIds.TryRemove(dialogue.ConnectionId, out _);
            }
        }
        catch
        {
            // Best-effort cleanup only; never let a failed cleanup trigger card movement or another turn-in.
        }
    }

    private async Task OnNpcDialogueClosingAsync(Player player)
    {
        string connectionId = $"{player.Connection.Remote}#{player.Id}";
        if (!_sessions.TryGetValue(connectionId, out SyntheticDialogue? dialogue)) return;
        if (dialogue.Player != player || !IsCurrentDialogue(dialogue)) return;

        _sessions.TryRemove(connectionId, out _);
        _tradeStates[player.Id] = "Stopped";
        try
        {
            if (_gatewayHost is not null)
            {
                await _gatewayHost.Bridge.TrySendAsync(
                    connectionId,
                    DivCardTraderProtocol.ChannelName,
                    new DivCardTraderStatus(false, "Lilly's Card Trade window closed."));
                await SendTradeStateAsync(connectionId, "Stopped", "Lilly's window closed. Reward routing stopped.", CancellationToken.None);
            }
        }
        catch
        {
            // The player may be disconnecting; the native close itself is already handled by LocalExile Core.
        }
    }

    private async Task ReplyAsync(string connectionId, bool isOpen, string message, CancellationToken cancellationToken)
    {
        if (_gatewayHost is null || _disposed) return;
        try
        {
            await _gatewayHost.Bridge.TrySendAsync(
                connectionId,
                DivCardTraderProtocol.ChannelName,
                new DivCardTraderStatus(isOpen, message),
                cancellationToken: cancellationToken);
        }
        catch
        {
            // Reply delivery must not interfere with the authoritative Gateway NPC state.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _toggleSubscription?.Dispose();
        _toggleSubscription = null;
        _closingSubscription?.Dispose();
        _closingSubscription = null;
        _autoDepositSubscription?.Dispose();
        _autoDepositSubscription = null;
        _tradeControlSubscription?.Dispose();
        _tradeControlSubscription = null;
        _depositPaused.Clear();
        _depositBusy.Clear();
        _turnInAttempts.Clear();
        _lastCardScanAt.Clear();
        _sessions.Clear();
        _lastSyntheticIds.Clear();
        _gatewayHost?.Dispose();
        _gatewayHost = null;
        _rewardRouter = null;
    }
}
