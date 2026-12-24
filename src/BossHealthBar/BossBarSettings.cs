using UnityEngine;

namespace HollowDuet.BossHealthBar;

public sealed class BossBarSettings
{
    public bool Enabled = true;
    public KeyCode ToggleKey = KeyCode.F8;
    public bool ShowExactHp = true;
    public bool ShowPercentage = true;
    public bool ShowDamageDelta = true;
    public float BarWidth = 680f;
    public float BarHeight = 13f;
    public float BottomOffset = 54f;
    public float UiScale = 1.0f;
    public int BossHpThreshold = 150;
    public int MaxVisibleBars = 3;
}
