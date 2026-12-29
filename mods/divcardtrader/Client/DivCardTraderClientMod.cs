using System.Globalization;
using System.Text;
using DivCardTrader.Shared;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;

namespace DivCardTrader.Client;

/// <summary>
/// DivCardTrader UI and native Lilly window bridge. Stash button attachment and positioning
/// continue to follow the proven Expanded Currencies pattern. Start/Stop controls full-stack card redemption and reward routing.
/// </summary>
public sealed class DivCardTraderClientMod : IClientMod
{
    private const string ButtonUiPath = "Metadata/UI/Mods/DivCardTrader/v030/Button.ui";
    private const string PanelUiPath = "Metadata/UI/Mods/DivCardTrader/v030/Panel.ui";
    // Stash-child coordinates use the stash panel's own centred coordinate space.
    private const float ButtonRightMargin = 80f;
    private const float ButtonTop = 100f;
    private const float ButtonW = 230f;
    private const float ButtonH = 48f;

    private IClientContext? _ctx;
    private bool _unloading;
    private bool _dirty = true;
    private bool _showPanel;
    private bool _personalStashOpen;
    private bool _divinationStashOpen;
    private bool _lillyTradeOpen;
    private bool _stashWasOpenForLilly;
    private float _lillyRequestCooldown;
    private bool _areaTransition;
    private int _settle = 15;
    private int _panelSeq;
    private double _sinceApply;
    private double _sinceHeartbeat;
    private nint _hudHandle;
    private nint _panelParentHandle;

    private IUiWindow? _buttonWindow;
    private IButton? _buttonFace;
    private nint _buttonParentHandle;
    private float _buttonSetX = float.NaN;
    private float _buttonSetY = float.NaN;
    private string _buttonTemplate = string.Empty;
    private IDisposable? _buttonFileRegistration;
    private IDisposable? _panelFileRegistration;

    private IUiWindow? _panelWindow;
    private ILabel? _statusLabel;
    private bool _panelFailed;
    private bool _buttonFailed;

    public void Load(IClientContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ctx = context;
        _unloading = false;
        _buttonTemplate = BuildButtonTemplate("DivCardTrader", ButtonW, ButtonH);

        context.Game.Frame += OnFrame;
        context.Game.Screens.ScreenChanged += OnScreenChanged;
        context.Game.Screens.ActiveStashTabChanged += OnActiveStashTabChanged;
        context.Game.Lifecycle.AreaLeft += OnAreaLeft;
        context.Game.Lifecycle.AreaEntered += OnAreaEntered;
        context.Game.Lifecycle.Disconnected += OnDisconnected;
        context.TrackDisposable(context.Net.On<DivCardTraderStatus>(status => DispatchOnGameThread(() =>
        {
            _lillyTradeOpen = status.IsOpen;
            _lillyRequestCooldown = 0f;
            if (!status.IsOpen) _stashWasOpenForLilly = false;
            context.Logger.Info($"DivCardTrader: server status (open={status.IsOpen}): {status.Message}");
            MarkDirty();
        }), "Status"));
        context.TrackDisposable(context.Net.On<DivCardTraderTradeControlStatus>(status => DispatchOnGameThread(() =>
        {
            if (_statusLabel is not null)
                _statusLabel.Text = status.State == "Running" ? "Trade started"
                    : status.State == "Stopped" ? "Trade stopped" : string.Empty;
            context.Logger.Info($"DivCardTrader: trade state ({status.State}).");
            MarkDirty();
        }), "TradeControlStatus"));
        context.Logger.Info("DivCardTrader 0.2.83 initialized (native HostRuleset bridge; shared protocol compiled into server and client).");
    }

    public void Unload()
    {
        _unloading = true;
        _showPanel = false;
        _personalStashOpen = false;
        _divinationStashOpen = false;
        _lillyTradeOpen = false;
        _stashWasOpenForLilly = false;
        if (_ctx is { } ctx)
        {
            ctx.Game.Frame -= OnFrame;
            ctx.Game.Screens.ScreenChanged -= OnScreenChanged;
            ctx.Game.Screens.ActiveStashTabChanged -= OnActiveStashTabChanged;
            ctx.Game.Lifecycle.AreaLeft -= OnAreaLeft;
            ctx.Game.Lifecycle.AreaEntered -= OnAreaEntered;
            ctx.Game.Lifecycle.Disconnected -= OnDisconnected;
        }
        ClosePanel();
        CloseStashButton();
        _ctx = null;
    }

    private static string BuildButtonTemplate(string label, float width, float height)
    {
        string w = width.ToString("0.##", CultureInfo.InvariantCulture);
        string h = height.ToString("0.##", CultureInfo.InvariantCulture);
        string clean = label.Replace('"', '\'').Replace('\n', ' ').Replace('\r', ' ');
        // Match QOL's proven native stash-button structure; keep only DCT-specific IDs and paths.
        return $$"""
            // DivCardTrader button; QOL-compatible native Frame/Button structure.
            <DEFINITIONS>
            begin Frame
                id = dct_button_p__SEQ__;
                size = {{w}}, {{h}};
                location = 0, 0;
                visible = true;
                mouse_enabled = true;
                propagate_properties = false;
                background_colour = argb( 236, 14, 12, 10 );
                pixel_border_colour = rgb( 137, 100, 64 );
                begin Button
                    id = dct_btn;
                    location = 0, 0;
                    size = {{w}}, {{h}};
                    text = "{{clean}}";
                end
            end
            """;
    }

    private string FreshPanel(string virtualPath, string template)
    {
        int seq = ++_panelSeq;
        string suffix = seq.ToString(CultureInfo.InvariantCulture);
        string body = template.Replace("__SEQ__", suffix, StringComparison.Ordinal);
        // Each DCT window gets a unique path and root ID. Use the same priority as
        // QOL rather than outranking other mods' virtual UI registrations.
        int slash = virtualPath.LastIndexOf('/');
        string path = virtualPath[..(slash + 1)] + "p" + suffix + virtualPath[slash..];
        IDisposable registration = _ctx!.Game.Files.RegisterVirtualTextFile(path, body, priority: 50);
        if (virtualPath == ButtonUiPath)
        {
            try { _buttonFileRegistration?.Dispose(); } catch { }
            _buttonFileRegistration = registration;
        }
        else if (virtualPath == PanelUiPath)
        {
            try { _panelFileRegistration?.Dispose(); } catch { }
            _panelFileRegistration = registration;
        }
        return path;
    }

    private const float PanelW = 600f;

    private string BuildPanelShell()
    {
        return """
            // DivCardTrader 0.2.83 panel
            <DEFINITIONS>
            begin Frame
                id = dct30_panel_p__SEQ__;
                size = 600, 500;
                location = 0, 0;
                visible = true;
                mouse_enabled = true;
                propagate_properties = false;
                background_colour = argb( 248, 12, 13, 18 );
                pixel_border_colour = rgb( 152, 114, 68 );
                begin Frame
                    id = dct30_title_row;
                    location = 16, 12;
                    size = 568, 54;
                    begin Label
                        id = dct_title_label;
                        size = 568, 54;
                        text_align = MiddleCentre;
                        font = Fonts.LargeSC;
                        foreground_colour = rgb( 236, 202, 142 );
                        outline_colour = rgb( 0, 0, 0 );
                        text = "Divination Card Trader";
                    end
                end
                begin Frame
                    id = dct30_status_row;
                    location = 20, 78;
                    size = 560, 34;
                    begin Label
                        id = dct_status_label;
                        size = 560, 34;
                        text_align = MiddleCentre;
                        font = Fonts.Normal;
                        foreground_colour = rgb( 196, 212, 224 );
                        outline_colour = rgb( 0, 0, 0 );
                        text = "";
                    end
                end
                begin Frame
                    id = dct30_lilly_row;
                    location = 20, 132;
                    size = 560, 48;
                    begin Button
                        id = dct_card_trade_button;
                        location = 130, 0;
                        size = 300, 42;
                        text = "CARD TRADE";
                    end
                end
                begin Frame
                    id = dct30_preview_row;
                    location = 24, 202;
                    size = 552, 64;
                    begin Label
                        id = dct_preview_label;
                        size = 552, 58;
                        text_align = MiddleCentre;
                        font = Fonts.Normal;
                        foreground_colour = rgb( 212, 198, 168 );
                        outline_colour = rgb( 0, 0, 0 );
                        text = "Rewards: Currency, affinity and fallback stash tabs.";
                    end
                end
                begin Frame
                    id = dct30_fallback_row;
                    location = 24, 270;
                    size = 552, 38;
                    begin Label
                        id = dct_fallback_label;
                        size = 552, 34;
                        text_align = MiddleCentre;
                        text = "Fallback stash keyword: Waypoint > Mods > DivCardTrader";
                    end
                end
                begin Frame
                    id = dct30_trade_row;
                    location = 24, 366;
                    size = 552, 48;
                    begin Button
                        id = dct_start_button;
                        location = 10, 0;
                        size = 250, 40;
                        text = "START TRADE";
                    end
                    begin Button
                        id = dct_stop_button;
                        location = 292, 0;
                        size = 250, 40;
                        text = "STOP TRADE";
                    end
                end
                begin Frame
                    id = dct30_close_row;
                    location = 24, 438;
                    size = 552, 42;
                    begin Button
                        id = dct_close_button;
                        location = 216, 0;
                        size = 120, 36;
                        text = "Close";
                    end
                end
            end
            """;
    }

    private void OnFrame(float dt)
    {
        if (_unloading || _ctx is null) return;
        _sinceApply += dt;
        _sinceHeartbeat += dt;
        if (_lillyRequestCooldown > 0f)
            _lillyRequestCooldown = Math.Max(0f, _lillyRequestCooldown - dt);
        bool needWork = _dirty || _areaTransition || _settle > 0;
        if (!needWork && _sinceHeartbeat < 1.5) return;
        if (needWork && _sinceApply < 0.08) return;
        _sinceApply = 0;
        _sinceHeartbeat = 0;
        try { Apply(); }
        catch (Exception ex) { _ctx.Logger.Warn("DivCardTrader: " + ex.Message); }
    }

    private void Apply()
    {
        IClientContext ctx = _ctx!;
        _dirty = false;
        if (_areaTransition) { _areaTransition = false; _settle = Math.Max(_settle, 15); }
        if (!ctx.Game.Screens.IsInGame) { _settle = Math.Max(_settle, 15); return; }

        IUiControl? hud = null;
        UiRect hudRect = default;
        try { hud = ctx.Game.Screens.GetPanelControl(GamePanel.Hud); if (hud is not null && hud.NativeHandle != 0) hudRect = hud.Rect; } catch { }
        if (hud is null || hud.NativeHandle == 0 || hudRect.Width <= 100f || hudRect.Height <= 100f)
        { _settle = Math.Max(_settle, 15); return; }

        if (_hudHandle != 0 && _hudHandle != hud.NativeHandle) ForgetAllWindows();
        _hudHandle = hud.NativeHandle;
        if (_settle > 0) { _settle--; return; }

        StashTabInfo? activeTab = null;
        try { activeTab = ctx.Game.Screens.ActiveStashTab; } catch { }
        // Keep the Lilly session context for the Divination action, but never let that
        // context force the HUD launcher to remain visible after the stash panel closes.
        bool preserveStashForLilly = _lillyTradeOpen && _stashWasOpenForLilly;
        // Match the broad personal-stash surface test used by Expanded Currencies:
        // any visible non-guild personal tab is eligible for mounting the DCT button.
        // Divination eligibility remains separate and gates the Lilly action itself.
        bool personalStashOpen = StashDctComponent.TryGetPersonalStashPanel(
            ctx, activeTab, preserveStashForLilly, out IUiControl? stashPanel,
            out UiRect stashRect, out bool divinationTabActive);
        if (!personalStashOpen) stashPanel = null;
        _personalStashOpen = personalStashOpen;
        if (divinationTabActive) _divinationStashOpen = true;
        else if (!_lillyTradeOpen) _divinationStashOpen = false;
        // Attach to the visible stash surface so the launcher is drawn above the stash UI,
        // rather than behind it as a HUD child.
        SyncStashButton(personalStashOpen, stashPanel, stashRect, activeTab);

        // Lilly replaces/hides the native stash screen. Keep the HUD-mounted DCT
        // panel alive for the duration of the Lilly session that was launched from
        // the Divination Stash; only hide the stash launcher itself.
        bool panelContextOpen = personalStashOpen || (_lillyTradeOpen && _stashWasOpenForLilly);
        if (!panelContextOpen) _showPanel = false;
        if (_panelWindow is { IsOpen: true } && _panelParentHandle != _hudHandle) ClosePanel();
        if (!_showPanel || !panelContextOpen)
        {
            if (_panelWindow is { IsOpen: true }) ClosePanel();
            return;
        }
        if (_panelFailed) return;
        if (_panelWindow is not { IsOpen: true }) MountPanelShell();
    }

    private void SyncStashButton(
        bool visible,
        IUiControl? stashPanel,
        UiRect stashRect,
        StashTabInfo? activeTab)
    {
        if (!visible)
        {
            if (_buttonWindow is { IsOpen: true } old && old.Visible)
                try { old.Visible = false; } catch { }
            return;
        }

        if (_buttonFailed || stashPanel is null || stashPanel.NativeHandle == 0) return;
        if (_buttonWindow is { IsOpen: true } && _buttonParentHandle != stashPanel.NativeHandle)
            CloseStashButton();

        if (_buttonWindow is not { IsOpen: true })
        {
            if (stashRect.Width <= 100f || stashRect.Height <= 100f) return;
            try
            {
                string path = FreshPanel(ButtonUiPath, _buttonTemplate);
                int seq = _panelSeq;
                var w = _ctx!.Game.Ui.CreateWindowInto(stashPanel, path, $"divcardtrader_button_p{seq}");
                if (w.NativeHandle == 0)
                {
                    try { w.Close(); } catch { }
                    CloseStashButton();
                    MarkButtonFailed("native stash button handle was zero");
                    return;
                }
                _buttonWindow = w;
                w.Visible = false;
                _buttonFace = w.Find<IButton>("dct_btn");
                if (_buttonFace is null)
                {
                    CloseStashButton();
                    MarkButtonFailed("the stash button control was missing");
                    return;
                }
                _buttonFace.Clicked += TogglePanel;
                _buttonParentHandle = stashPanel.NativeHandle;
                _buttonSetX = _buttonSetY = float.NaN;
                _ctx.Logger.Info(
                    $"DivCardTrader: stash button mounted on stash panel; stashParent=0x{_buttonParentHandle:X}; " +
                    $"stashHandle=0x{stashPanel?.NativeHandle ?? 0:X}; stashRect=(x={stashRect.X:0.##},y={stashRect.Y:0.##},w={stashRect.Width:0.##},h={stashRect.Height:0.##}); " +
                    $"tab={activeTab?.Type.ToString() ?? "unknown"}.");
            }
            catch (Exception ex)
            {
                CloseStashButton();
                MarkButtonFailed(ex.Message);
                return;
            }
        }

        // Position near the stash panel's upper-right corner, using parent-centred coordinates.
        float targetLeft = Math.Max(12f, stashRect.Width - ButtonW - ButtonRightMargin);
        float x = targetLeft - (stashRect.Width - ButtonW) / 2f;
        float y = ButtonTop - (stashRect.Height - ButtonH) / 2f;
        if (!float.IsFinite(x) || !float.IsFinite(y))
        {
            _ctx?.Logger.Warn($"DivCardTrader: skipped invalid stash button position x={x}, y={y}.");
            return;
        }

        bool positionChanged = !float.IsFinite(_buttonSetX) || !float.IsFinite(_buttonSetY)
            || Math.Abs(_buttonSetX - x) > 0.5f || Math.Abs(_buttonSetY - y) > 0.5f;
        if (positionChanged)
        {
            try
            {
                _buttonWindow!.SetPosition(x, y);
                _buttonSetX = x;
                _buttonSetY = y;
                UiRect actual = _buttonWindow.Rect;
                _ctx!.Logger.Info(
                    $"DivCardTrader: stash button positioned at ({actual.X:0.##},{actual.Y:0.##}); " +
                    $"centerOffset=({x:0.##},{y:0.##}); parent=0x{_buttonParentHandle:X}.");
            }
            catch (Exception ex)
            {
                _ctx?.Logger.Warn($"DivCardTrader: stash button positioning failed: {ex.Message}");
            }
        }
        if (!_buttonWindow!.Visible)
            _buttonWindow.Visible = true;
    }

    private void TogglePanel()
    {
        if (_unloading || !_personalStashOpen) return;
        _showPanel = !_showPanel;
        if (_showPanel) _panelFailed = false;
        _dirty = true;
    }

    private void MountPanelShell()
    {
        if (_ctx is null || _panelWindow is { IsOpen: true } || _panelFailed) return;
        IUiControl? hud = null;
        try { hud = _ctx.Game.Screens.GetPanelControl(GamePanel.Hud); } catch { }
        if (hud is null || hud.NativeHandle == 0 || hud.Rect.Width <= 100f || hud.Rect.Height <= 100f) return;
        try
        {
            string path = FreshPanel(PanelUiPath, BuildPanelShell());
            int seq = _panelSeq;
            IUiWindow w = _ctx.Game.Ui.CreateWindowInto(hud, path, $"divcardtrader_panel_p{seq}");
            if (w.NativeHandle == 0)
            {
                try { w.Close(); } catch { }
                try { _panelFileRegistration?.Dispose(); } catch { }
                _panelFileRegistration = null;
                MarkPanelFailed("native window handle was zero");
                return;
            }
            // Place the compact mod panel beside Lilly's native dialogue, not over it.
            UiRect hudRect = hud.Rect;
            UiRect lillyRect = default;
            bool hasLillyRect = false;
            try
            {
                IUiControl? lilly = _ctx.Game.Screens.GetPanelControl(GamePanel.NpcDialogue);
                if (lilly is { NativeHandle: not 0, Visible: true })
                {
                    lillyRect = lilly.Rect;
                    hasLillyRect = lillyRect.Width > 100f && lillyRect.Height > 100f;
                }
            }
            catch { }
            float panelX;
            if (hasLillyRect)
            {
                float rightSpace = hudRect.X + hudRect.Width - (lillyRect.X + lillyRect.Width);
                float leftSpace = lillyRect.X - hudRect.X;
                float centerX = rightSpace >= PanelW + 20f
                    ? lillyRect.X + lillyRect.Width + 20f + PanelW / 2f
                    : leftSpace >= PanelW + 20f
                        ? lillyRect.X - 20f - PanelW / 2f
                        : rightSpace >= leftSpace
                            ? hudRect.X + hudRect.Width - PanelW / 2f
                            : hudRect.X + PanelW / 2f;
                panelX = centerX - (hudRect.X + hudRect.Width / 2f);
            }
            else panelX = 0f;
            w.SetPosition(panelX, 0f);
            _panelWindow = w;
            _panelParentHandle = hud.NativeHandle;
            w.Closed += () =>
            {
                if (ReferenceEquals(_panelWindow, w))
                {
                    _panelWindow = null;
                    _statusLabel = null;
                    _showPanel = false;
                    try { _panelFileRegistration?.Dispose(); } catch { }
                    _panelFileRegistration = null;
                    _dirty = true;
                }
            };
            _statusLabel = w.Find<ILabel>("dct_status_label");
            if (w.Find<IButton>("dct_card_trade_button") is { } cardTrade)
                cardTrade.Clicked += RequestLillyCardTrade;
            if (w.Find<IButton>("dct_start_button") is { } start) start.Clicked += StartTrade;
            if (w.Find<IButton>("dct_stop_button") is { } stop) stop.Clicked += StopTrade;
            if (w.Find<IButton>("dct_close_button") is { } close) close.Clicked += ClosePanel;
            _ctx.Logger.Info($"DivCardTrader: compact panel mounted via HUD (parent=0x{_panelParentHandle:X}).");
        }
        catch (Exception ex)
        {
            try { _panelFileRegistration?.Dispose(); } catch { }
            _panelFileRegistration = null;
            MarkPanelFailed(ex.Message);
        }
    }

    private void StartTrade()
    {
        if (_unloading || _ctx is not { } ctx) return;
        if (!_lillyTradeOpen)
        {
            return;
        }
        ctx.Net.Send(new DivCardTraderTradeControlRequest(true), "TradeControl");
    }

    private void StopTrade()
    {
        if (_unloading || _ctx is not { } ctx) return;
        ctx.Net.Send(new DivCardTraderTradeControlRequest(false), "TradeControl");
    }

    private void RequestLillyCardTrade()
    {
        if (_unloading || _ctx is not { } ctx) return;
        if (_lillyRequestCooldown > 0f || _lillyTradeOpen) return;
        if (!_divinationStashOpen || !_personalStashOpen)
        {
            return;
        }

        _lillyRequestCooldown = 1.5f;
        _stashWasOpenForLilly = _divinationStashOpen;
        // Set this before sending: the native window can appear before the status reply
        // reaches the client, so the first frame must already preserve the stash context.
        _lillyTradeOpen = true;
        MarkDirty();
        ctx.Logger.Info("DivCardTrader: sending native Lilly Card Trade request to Gateway; preserving the open Divination Stash context.");
        try
        {
            ctx.Net.Send(new DivCardTraderToggleRequest(), "Toggle");
        }
        catch (Exception ex)
        {
            _lillyTradeOpen = false;
            _stashWasOpenForLilly = false;
            MarkDirty();
            ctx.Logger.Warn("DivCardTrader: Card Trade request failed: " + ex);
        }
    }

    private void DispatchOnGameThread(Action action)
    {
        if (_ctx is not { } ctx) return;
        if (ctx.Scheduler.IsOnGameThread) action();
        else ctx.Scheduler.RunOnGameThread(action);
    }

    private void MarkButtonFailed(string reason)
    {
        _buttonFailed = true;
        _ctx?.Logger.Warn("DivCardTrader: stash button creation stopped until HUD/area refresh: " + reason);
    }

    private void MarkPanelFailed(string reason)
    {
        _panelFailed = true;
        _showPanel = false;
        _ctx?.Logger.Warn("DivCardTrader: panel creation disabled until HUD/area refresh: " + reason);
    }

    private void ClosePanel()
    {
        // Clear the desired state before closing. Otherwise the next Apply() sees
        // _showPanel=true and immediately mounts the popup again.
        _showPanel = false;
        IUiWindow? old = _panelWindow;
        _panelWindow = null;
        _statusLabel = null;
        _panelParentHandle = 0;
        try { if (old is { IsOpen: true }) old.Close(); } catch { }
        try { _panelFileRegistration?.Dispose(); } catch { }
        _panelFileRegistration = null;
    }

    private void CloseStashButton()
    {
        IUiWindow? old = _buttonWindow;
        _buttonWindow = null; _buttonFace = null; _buttonParentHandle = 0;
        _buttonSetX = _buttonSetY = float.NaN;
        try { if (old is { IsOpen: true }) old.Close(); } catch { }
        try { _buttonFileRegistration?.Dispose(); } catch { }
        _buttonFileRegistration = null;
    }

    private void ForgetAllWindows()
    {
        // A replaced HUD invalidates child handles; drop references without calling Close on stale native controls.
        _buttonWindow = null; _buttonFace = null; _buttonParentHandle = 0;
        _buttonSetX = _buttonSetY = float.NaN;
        _panelWindow = null; _panelParentHandle = 0;
        _statusLabel = null;
        try { _buttonFileRegistration?.Dispose(); } catch { }
        _buttonFileRegistration = null;
        try { _panelFileRegistration?.Dispose(); } catch { }
        _panelFileRegistration = null;
        _panelFailed = false;
        _buttonFailed = false;
        _settle = 15;
    }

    private void OnScreenChanged(ScreenChangedEventArgs _) => MarkDirty();
    private void OnActiveStashTabChanged(ActiveStashTabChangedEventArgs _) => MarkDirty();
    private void OnAreaLeft(string _)
    {
        _areaTransition = true; _showPanel = false; _personalStashOpen = false; _divinationStashOpen = false;
        _lillyTradeOpen = false; _stashWasOpenForLilly = false;
        ClosePanel(); CloseStashButton(); _hudHandle = 0; _panelFailed = false; _buttonFailed = false; _settle = 15; MarkDirty();
    }
    private void OnAreaEntered(AreaEventArgs _) { _areaTransition = true; _settle = 15; MarkDirty(); }
    private void OnDisconnected(string? _)
    {
        _showPanel = false; _personalStashOpen = false; _divinationStashOpen = false; _lillyTradeOpen = false; _stashWasOpenForLilly = false;
        ClosePanel(); CloseStashButton(); _panelFailed = false; _buttonFailed = false; MarkDirty();
    }
    private void MarkDirty() => _dirty = true;
}
