using MinecraftTouch.Models;

namespace MinecraftTouch.Services;

/// <summary>所有自动模式切换共用的确认逻辑；按键动作仅提示，不代替游戏实际状态。</summary>
internal sealed class GameInputModeTracker
{
    internal const int MenuConfirmationMilliseconds = 500;
    internal const int MaximumSampleGapMilliseconds = 350;
    internal const int MenuActionSettleMilliseconds = 180;
    private const int RequestedMenuConfirmationMilliseconds = 100;
    private const int MenuRequestMilliseconds = 1500;

    // 未确认进入世界前按菜单处理；未知采样不得显示移动/动作键。
    public bool IsMenu { get; private set; } = true;
    private bool _hasMenuCandidate;
    private long _candidateSince;
    private long _lastMenuSampleAt;
    private bool? _requestedMenu;
    private long _requestExpiresAt;
    private long _observeAfter;

    public void ResetCandidate() => _hasMenuCandidate = false;

    public void Request(TouchMenuAction action, long now)
    {
        if (action == TouchMenuAction.None) return;
        ResetCandidate();
        _requestedMenu = action == TouchMenuAction.Open || (action == TouchMenuAction.Toggle && !IsMenu);
        _requestExpiresAt = now + MenuRequestMilliseconds;
        _observeAfter = now + MenuActionSettleMilliseconds;
    }

    public void AfterMenuInteraction()
    {
        ResetCandidate();
        _requestedMenu = null;
        _observeAfter = 0;
    }

    // 保留自定义 MENU 命令的人工模式切换能力。
    public void ToggleManually(long now)
    {
        IsMenu = !IsMenu;
        AfterMenuInteraction();
        _observeAfter = now + 700;
    }

    public bool Observe(bool? menu, long now)
    {
        if (now < _observeAfter || !menu.HasValue)
        {
            ResetCandidate();
            return false;
        }
        if (now >= _requestExpiresAt) _requestedMenu = null;

        if (!menu.Value)
        {
            ResetCandidate();
            if (_requestedMenu == false) _requestedMenu = null;
            if (!IsMenu) return false;
            IsMenu = false; // 可靠的游戏抓取证据立即恢复按键，不再等待第二个样本。
            return true;
        }
        if (IsMenu)
        {
            ResetCandidate();
            if (_requestedMenu == true) _requestedMenu = null;
            return false;
        }

        if (!_hasMenuCandidate || now - _lastMenuSampleAt > MaximumSampleGapMilliseconds)
        {
            _hasMenuCandidate = true;
            _candidateSince = now;
        }
        _lastMenuSampleAt = now;
        // 显式打开菜单仍须得到游戏确认；其他菜单要求连续、间隔足够短的可靠样本。
        var confirmation = _requestedMenu == true ? RequestedMenuConfirmationMilliseconds : MenuConfirmationMilliseconds;
        if (now - _candidateSince < confirmation) return false;
        IsMenu = true;
        _requestedMenu = null;
        ResetCandidate();
        return true;
    }

    // 落指只能用可靠证据恢复游戏；绝不凭一次读数进入菜单、隐藏移动/动作键。
    public bool ObserveAtContact(bool? menu, long now) => menu == false && Observe(false, now);
}
