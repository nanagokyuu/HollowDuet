using System;
using UnityEngine;

namespace HollowDuet.BossHealthBar;

internal sealed class BossBarEntry
{
    internal const int PlaceholderHp = 9999;

    internal HealthManager Hm;
    internal int MaxHp;
    internal int CurrentHp;
    internal float DisplayHp;
    internal float TrailHp;
    internal float TrailHoldTimer;
    internal float HitFlash;
    internal int RecentDamage;
    internal float RecentDamageTimer;
    internal float Alpha;
    internal bool HasTakenDamage;
    internal bool IsBossSceneMember;
    internal bool Dead;
    internal float DeadElapsed;
    internal bool InPhaseTransition;
    internal int PreTransitionHp;
    internal string JournalName;
    internal string Name;
    internal int Order;

    internal BossBarEntry(
        HealthManager hm,
        int maxHp,
        int curHp,
        string journalName,
        string displayName,
        bool isBossSceneMember,
        int order)
    {
        Hm = hm;
        MaxHp = Math.Max(1, maxHp);
        CurrentHp = Math.Max(0, curHp);
        DisplayHp = CurrentHp;
        TrailHp = CurrentHp;
        JournalName = journalName;
        Name = displayName;
        IsBossSceneMember = isBossSceneMember;
        Order = order;
    }

    internal void RegisterHit(int damage)
    {
        if (damage <= 0) return;
        HasTakenDamage = true;
        HitFlash = 1f;
        TrailHoldTimer = 0.28f;
        if (RecentDamageTimer > 0f) RecentDamage += damage;
        else RecentDamage = damage;
        RecentDamageTimer = 1.35f;
    }

    internal void EnterPhaseTransition(bool emptied)
    {
        InPhaseTransition = true;
        PreTransitionHp = CurrentHp;
        if (emptied) CurrentHp = 0;
    }

    internal void ExitPhaseTransition(int newHp)
    {
        InPhaseTransition = false;
        if (newHp > MaxHp && newHp < PlaceholderHp) MaxHp = newHp;
        CurrentHp = Math.Max(0, newHp);
        if (newHp > 20)
        {
            Dead = false;
            DeadElapsed = 0f;
            DisplayHp = CurrentHp;
            TrailHp = CurrentHp;
        }
    }

    internal void SyncObservedHp(int observedHp, bool isDead)
    {
        if (observedHp >= PlaceholderHp)
        {
            if (!InPhaseTransition) EnterPhaseTransition(false);
            return;
        }

        if (InPhaseTransition && observedHp > 0 && observedHp < PlaceholderHp)
        {
            ExitPhaseTransition(observedHp);
            return;
        }

        var clamped = Math.Max(0, observedHp);
        if (clamped > MaxHp)
        {
            MaxHp = clamped;
            if (!HasTakenDamage)
            {
                DisplayHp = clamped;
                TrailHp = clamped;
            }
        }

        if (clamped < CurrentHp)
        {
            var delta = CurrentHp - clamped;
            CurrentHp = clamped;
            RegisterHit(delta);
        }
        else if (clamped > CurrentHp)
        {
            // Phase heal / reset
            CurrentHp = clamped;
            if (clamped > 20)
            {
                Dead = false;
                DeadElapsed = 0f;
            }
            if (TrailHp < clamped) TrailHp = clamped;
        }

        if ((isDead || CurrentHp <= 0) && !InPhaseTransition)
        {
            CurrentHp = 0;
            Dead = true;
        }
    }

    internal void Tick(float dt)
    {
        var lerpRate = 1f - Mathf.Exp(-18f * dt);
        DisplayHp = Mathf.Lerp(DisplayHp, CurrentHp, lerpRate);
        if (Mathf.Abs(DisplayHp - CurrentHp) < 0.25f) DisplayHp = CurrentHp;

        if (TrailHoldTimer > 0f)
        {
            TrailHoldTimer = Mathf.Max(0f, TrailHoldTimer - dt);
        }
        else if (TrailHp > DisplayHp)
        {
            var speed = Mathf.Max(MaxHp * 0.42f, (TrailHp - DisplayHp) * 5.2f);
            TrailHp = Mathf.Max(DisplayHp, TrailHp - speed * dt);
        }
        else
        {
            TrailHp = DisplayHp;
        }

        if (HitFlash > 0f) HitFlash = Mathf.Max(0f, HitFlash - dt * 4.5f);
        if (RecentDamageTimer > 0f)
        {
            RecentDamageTimer = Mathf.Max(0f, RecentDamageTimer - dt);
            if (RecentDamageTimer <= 0f) RecentDamage = 0;
        }

        if (Dead)
        {
            DeadElapsed += dt;
            var fade = DeadElapsed < 0.45f ? 1f : 1f - Mathf.Clamp01((DeadElapsed - 0.45f) / 0.55f);
            Alpha = Mathf.MoveTowards(Alpha, fade, dt * 6f);
        }
        else
        {
            Alpha = Mathf.MoveTowards(Alpha, 1f, dt * 6f);
        }
    }
}
