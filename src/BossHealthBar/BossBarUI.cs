using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HollowDuet.BossHealthBar;

// Silksong-styled bottom Boss HP Bar UI matching SilksongBossHealthBar v1.1.1:
// crimson silk gradient fill, warm ivory damage trail, gold frame with tapered needle wings,
// quarter tick marks, vignette backdrop, boss name + HP/percentage/recent-damage readout.
internal sealed class BossBarUI : IDisposable
{
    private const int PoolSize = 4;

    private readonly GameObject canvasGo;
    private readonly CanvasGroup rootGroup;
    private readonly RectTransform stackRoot;
    private readonly BarWidget[] pool = new BarWidget[PoolSize];
    private readonly Font uiFont;
    private readonly List<Object> createdAssets = new();

    private readonly Sprite backdropSprite;
    private readonly Sprite fillSprite;
    private readonly Sprite trailSprite;
    private readonly Sprite solidSprite;
    private readonly Sprite ornamentLeftSprite;
    private readonly Sprite ornamentRightSprite;

    internal BossBarUI()
    {
        uiFont = LoadFont();

        backdropSprite = MakeSprite(CreateBackdropTexture(256, 64));
        fillSprite = MakeSprite(CreateVerticalGradientTexture(
            4, 32,
            new Color(0.56f, 0.08f, 0.16f, 1f),
            new Color(0.84f, 0.19f, 0.28f, 1f),
            new Color(0.96f, 0.42f, 0.48f, 1f)));
        trailSprite = MakeSprite(CreateVerticalGradientTexture(
            4, 16,
            new Color(0.76f, 0.67f, 0.52f, 0.92f),
            new Color(0.95f, 0.89f, 0.76f, 0.96f),
            new Color(1f, 0.96f, 0.88f, 0.98f)));
        solidSprite = MakeSprite(CreateSolidTexture(Color.white));
        ornamentLeftSprite = MakeSprite(CreateNeedleWingTexture(40, 12, pointLeft: true));
        ornamentRightSprite = MakeSprite(CreateNeedleWingTexture(40, 12, pointLeft: false));

        canvasGo = new GameObject("SilksongBossHealthBar_Canvas");
        Object.DontDestroyOnLoad(canvasGo);

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 55;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        rootGroup = canvasGo.AddComponent<CanvasGroup>();
        rootGroup.alpha = 0f;
        rootGroup.interactable = false;
        rootGroup.blocksRaycasts = false;

        var stackGo = new GameObject("StackRoot");
        stackGo.transform.SetParent(canvasGo.transform, false);
        stackRoot = stackGo.AddComponent<RectTransform>();
        stackRoot.anchorMin = new Vector2(0.5f, 0f);
        stackRoot.anchorMax = new Vector2(0.5f, 0f);
        stackRoot.pivot = new Vector2(0.5f, 0f);
        stackRoot.anchoredPosition = new Vector2(0f, 54f);
        stackRoot.sizeDelta = new Vector2(900f, 360f);

        for (var i = 0; i < PoolSize; i++)
        {
            pool[i] = new BarWidget(
                stackRoot,
                uiFont,
                backdropSprite,
                fillSprite,
                trailSprite,
                solidSprite,
                ornamentLeftSprite,
                ornamentRightSprite);
            pool[i].SetActive(false);
        }
    }

    internal void Render(List<BossBarEntry> entries, float globalAlpha, BossBarSettings settings)
    {
        if (canvasGo == null) return;

        var show = globalAlpha > 0.005f && entries.Count > 0;
        rootGroup.alpha = show ? globalAlpha : 0f;

        var scale = Mathf.Clamp(settings.UiScale, 0.6f, 1.8f);
        stackRoot.localScale = new Vector3(scale, scale, 1f);
        stackRoot.anchoredPosition = new Vector2(0f, Mathf.Clamp(settings.BottomOffset, 20f, 300f));

        var barW = Mathf.Clamp(settings.BarWidth, 320f, 1200f);
        var barH = Mathf.Clamp(settings.BarHeight, 6f, 28f);
        var maxBars = Mathf.Clamp(settings.MaxVisibleBars, 1, PoolSize);
        var count = show ? Math.Min(entries.Count, maxBars) : 0;
        var stepY = barH + 46f;

        for (var i = 0; i < PoolSize; i++)
        {
            if (i < count)
            {
                pool[i].SetActive(true);
                pool[i].UpdateLayout(barW, barH, i * stepY);
                pool[i].UpdateData(entries[i], settings.ShowExactHp, settings.ShowPercentage, settings.ShowDamageDelta);
            }
            else
            {
                pool[i].SetActive(false);
            }
        }
    }

    public void Dispose()
    {
        if (canvasGo != null) Object.Destroy(canvasGo);
        for (var i = 0; i < createdAssets.Count; i++)
        {
            if (createdAssets[i] != null) Object.Destroy(createdAssets[i]);
        }
        createdAssets.Clear();
    }

    private Sprite MakeSprite(Texture2D tex)
    {
        createdAssets.Add(tex);
        var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        createdAssets.Add(sprite);
        return sprite;
    }

    private Font LoadFont()
    {
        try
        {
            var isMac = Application.platform == RuntimePlatform.OSXPlayer ||
                        Application.platform == RuntimePlatform.OSXEditor;
            var candidates = isMac
                ? new[] { "PingFang SC", "Hiragino Sans GB", "STHeiti", "Heiti SC", "Songti SC", "Arial Unicode MS", "Arial" }
                : new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "PingFang SC", "Arial" };
            var osFont = Font.CreateDynamicFontFromOSFont(candidates, 24);
            if (osFont != null)
            {
                createdAssets.Add(osFont);
                return osFont;
            }
        }
        catch
        {
            // Fall through to Unity's built-in font.
        }

        // Unity 2020.2 uses Arial.ttf (LegacyRuntime.ttf was introduced in Unity 2022).
        var builtin = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (builtin != null) return builtin;
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    private static Texture2D CreateSolidTexture(Color c)
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        tex.SetPixels(new[] { c, c, c, c });
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateVerticalGradientTexture(int w, int h, Color bottom, Color mid, Color topSheen)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[w * h];
        for (var y = 0; y < h; y++)
        {
            var t = h <= 1 ? 1f : (float)y / (h - 1);
            var col = t < 0.86f
                ? Color.Lerp(bottom, mid, t / 0.86f)
                : Color.Lerp(mid, topSheen, (t - 0.86f) / 0.14f);
            for (var x = 0; x < w; x++) pixels[y * w + x] = col;
        }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateBackdropTexture(int w, int h)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[w * h];
        for (var y = 0; y < h; y++)
        {
            var ny = Mathf.Abs((float)y / (h - 1) * 2f - 1f);
            var vy = 1f - Mathf.SmoothStep(0.25f, 1f, ny);
            for (var x = 0; x < w; x++)
            {
                var nx = Mathf.Abs((float)x / (w - 1) * 2f - 1f);
                var vx = 1f - Mathf.SmoothStep(0.62f, 1f, nx);
                var alpha = vx * vy * 0.62f;
                pixels[y * w + x] = new Color(0.03f, 0.02f, 0.03f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateNeedleWingTexture(int w, int h, bool pointLeft)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color[w * h];
        var halfH = (h - 1) * 0.5f;
        var baseColor = new Color(0.86f, 0.80f, 0.67f, 0.90f);

        for (var y = 0; y < h; y++)
        {
            var dy = Mathf.Abs(y - halfH) / Math.Max(1f, halfH);
            for (var x = 0; x < w; x++)
            {
                // u = 0 at bar-attached base, u = 1 at needle tip.
                var u = pointLeft ? 1f - (float)x / (w - 1) : (float)x / (w - 1);
                var halfProfile = u < 0.22f
                    ? Mathf.Lerp(0.92f, 0.45f, u / 0.22f)
                    : Mathf.Lerp(0.45f, 0f, Mathf.Pow((u - 0.22f) / 0.78f, 1.4f));
                var edge = 1f - Mathf.SmoothStep(halfProfile - 0.15f, halfProfile + 0.15f, dy);
                var alpha = edge * (1f - u * 0.35f) * baseColor.a;
                pixels[y * w + x] = new Color(baseColor.r, baseColor.g, baseColor.b, Mathf.Clamp01(alpha));
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private sealed class BarWidget
    {
        private readonly GameObject rootGo;
        private readonly RectTransform rootRect;
        private readonly CanvasGroup group;
        private readonly RectTransform backdropRect;
        private readonly RectTransform frameRect;
        private readonly RectTransform trackRect;
        private readonly RectTransform trailRect;
        private readonly RectTransform fillRect;
        private readonly RectTransform flashRect;
        private readonly Image flashImage;
        private readonly RectTransform wingLeftRect;
        private readonly RectTransform wingRightRect;
        private readonly RectTransform[] ticks = new RectTransform[3];
        private readonly Text nameText;
        private readonly Text valueText;
        private readonly RectTransform nameRect;
        private readonly RectTransform valueRect;

        private float lastW = -1f;
        private float lastH = -1f;
        private float lastY = float.NaN;
        private string lastName = "";
        private string lastValueStr = "";

        internal BarWidget(
            RectTransform parent,
            Font font,
            Sprite backdropSprite,
            Sprite fillSprite,
            Sprite trailSprite,
            Sprite solidSprite,
            Sprite wingLeftSprite,
            Sprite wingRightSprite)
        {
            rootGo = new GameObject("BossBar");
            rootGo.transform.SetParent(parent, false);
            rootRect = rootGo.AddComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0f);
            rootRect.anchorMax = new Vector2(0.5f, 0f);
            rootRect.pivot = new Vector2(0.5f, 0f);
            group = rootGo.AddComponent<CanvasGroup>();

            backdropRect = CreateImage("Backdrop", rootRect, backdropSprite, Color.white).rectTransform;
            backdropRect.anchorMin = new Vector2(0.5f, 0.5f);
            backdropRect.anchorMax = new Vector2(0.5f, 0.5f);
            backdropRect.pivot = new Vector2(0.5f, 0.5f);

            frameRect = CreateImage("Frame", rootRect, solidSprite, new Color(0.84f, 0.77f, 0.63f, 0.78f)).rectTransform;
            frameRect.anchorMin = new Vector2(0.5f, 0f);
            frameRect.anchorMax = new Vector2(0.5f, 0f);
            frameRect.pivot = new Vector2(0.5f, 0f);

            trackRect = CreateImage("Track", frameRect, solidSprite, new Color(0.08f, 0.06f, 0.08f, 0.92f)).rectTransform;
            trackRect.anchorMin = Vector2.zero;
            trackRect.anchorMax = Vector2.one;
            trackRect.offsetMin = new Vector2(1.5f, 1.5f);
            trackRect.offsetMax = new Vector2(-1.5f, -1.5f);

            trailRect = CreateImage("Trail", trackRect, trailSprite, Color.white).rectTransform;
            trailRect.anchorMin = Vector2.zero;
            trailRect.anchorMax = Vector2.one;
            trailRect.offsetMin = Vector2.zero;
            trailRect.offsetMax = Vector2.zero;

            fillRect = CreateImage("Fill", trackRect, fillSprite, Color.white).rectTransform;
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            flashImage = CreateImage("Flash", trackRect, solidSprite, new Color(1f, 1f, 1f, 0f));
            flashRect = flashImage.rectTransform;
            flashRect.anchorMin = Vector2.zero;
            flashRect.anchorMax = Vector2.one;
            flashRect.offsetMin = Vector2.zero;
            flashRect.offsetMax = Vector2.zero;

            for (var i = 0; i < 3; i++)
            {
                var frac = (i + 1) * 0.25f;
                var tick = CreateImage($"Tick_{i}", trackRect, solidSprite, new Color(0.95f, 0.90f, 0.78f, 0.20f)).rectTransform;
                tick.anchorMin = new Vector2(frac, 0f);
                tick.anchorMax = new Vector2(frac, 1f);
                tick.pivot = new Vector2(0.5f, 0.5f);
                tick.sizeDelta = new Vector2(1f, 0f);
                tick.anchoredPosition = Vector2.zero;
                ticks[i] = tick;
            }

            wingLeftRect = CreateImage("WingLeft", frameRect, wingLeftSprite, Color.white).rectTransform;
            wingLeftRect.anchorMin = new Vector2(0f, 0.5f);
            wingLeftRect.anchorMax = new Vector2(0f, 0.5f);
            wingLeftRect.pivot = new Vector2(1f, 0.5f);

            wingRightRect = CreateImage("WingRight", frameRect, wingRightSprite, Color.white).rectTransform;
            wingRightRect.anchorMin = new Vector2(1f, 0.5f);
            wingRightRect.anchorMax = new Vector2(1f, 0.5f);
            wingRightRect.pivot = new Vector2(0f, 0.5f);

            nameText = CreateText("BossName", rootRect, font, 21, TextAnchor.LowerLeft, new Color(0.97f, 0.94f, 0.88f, 1f));
            nameRect = nameText.rectTransform;
            nameRect.anchorMin = new Vector2(0.5f, 0f);
            nameRect.anchorMax = new Vector2(0.5f, 0f);
            nameRect.pivot = new Vector2(0.5f, 0f);

            valueText = CreateText("HpValue", rootRect, font, 17, TextAnchor.LowerRight, new Color(0.91f, 0.86f, 0.76f, 0.96f));
            valueText.supportRichText = true;
            valueRect = valueText.rectTransform;
            valueRect.anchorMin = new Vector2(0.5f, 0f);
            valueRect.anchorMax = new Vector2(0.5f, 0f);
            valueRect.pivot = new Vector2(0.5f, 0f);
        }

        internal void SetActive(bool active)
        {
            if (rootGo.activeSelf != active) rootGo.SetActive(active);
        }

        internal void UpdateLayout(float barW, float barH, float posY)
        {
            if (Mathf.Approximately(lastW, barW) && Mathf.Approximately(lastH, barH) && Mathf.Approximately(lastY, posY))
                return;

            lastW = barW;
            lastH = barH;
            lastY = posY;

            var totalH = barH + 34f;
            rootRect.sizeDelta = new Vector2(barW + 120f, totalH);
            rootRect.anchoredPosition = new Vector2(0f, posY);

            backdropRect.sizeDelta = new Vector2(barW + 170f, totalH + 22f);
            backdropRect.anchoredPosition = new Vector2(0f, 2f);

            frameRect.sizeDelta = new Vector2(barW, barH);
            frameRect.anchoredPosition = new Vector2(0f, 4f);

            var wingW = Mathf.Clamp(barH * 2.8f, 28f, 48f);
            var wingH = Mathf.Clamp(barH * 0.85f, 8f, 16f);
            wingLeftRect.sizeDelta = new Vector2(wingW, wingH);
            wingLeftRect.anchoredPosition = new Vector2(2f, 0f);
            wingRightRect.sizeDelta = new Vector2(wingW, wingH);
            wingRightRect.anchoredPosition = new Vector2(-2f, 0f);

            var labelY = barH + 9f;
            nameRect.sizeDelta = new Vector2(barW - 2f, 28f);
            nameRect.anchoredPosition = new Vector2(0f, labelY);

            valueRect.sizeDelta = new Vector2(barW - 2f, 26f);
            valueRect.anchoredPosition = new Vector2(0f, labelY + 1f);
        }

        internal void UpdateData(BossBarEntry entry, bool showExact, bool showPercent, bool showDelta)
        {
            group.alpha = entry.Alpha;

            var max = Mathf.Max(1f, entry.MaxHp);
            var fillRatio = Mathf.Clamp01(entry.DisplayHp / max);
            var trailRatio = Mathf.Clamp01(Mathf.Max(entry.TrailHp, entry.DisplayHp) / max);

            fillRect.anchorMax = new Vector2(fillRatio, 1f);
            trailRect.anchorMax = new Vector2(trailRatio, 1f);

            var c = flashImage.color;
            c.a = entry.HitFlash * 0.48f;
            flashImage.color = c;

            if (!string.Equals(lastName, entry.Name, StringComparison.Ordinal))
            {
                lastName = entry.Name;
                nameText.text = lastName;
            }

            var valueStr = BuildValueString(entry, showExact, showPercent, showDelta);
            if (!string.Equals(lastValueStr, valueStr, StringComparison.Ordinal))
            {
                lastValueStr = valueStr;
                valueText.text = lastValueStr;
            }
        }

        private static string BuildValueString(BossBarEntry entry, bool showExact, bool showPercent, bool showDelta)
        {
            var deltaPart = showDelta && entry.RecentDamage > 0 && entry.RecentDamageTimer > 0f
                ? $"<color=#F2B8A2>-{entry.RecentDamage}</color>   "
                : "";

            var exactPart = showExact ? $"{entry.CurrentHp} / {entry.MaxHp}" : "";
            var pct = Mathf.Clamp((float)entry.CurrentHp / Mathf.Max(1, entry.MaxHp) * 100f, 0f, 100f);
            var pctPart = showPercent
                ? (showExact ? $"  <color=#C7BEA9>({pct:0.#}%)</color>" : $"{pct:0.#}%")
                : "";

            return deltaPart + exactPart + pctPart;
        }

        private static Image CreateImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static Text CreateText(string name, Transform parent, Font font, int fontSize, TextAnchor align, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<Text>();
            text.font = font;
            text.fontSize = fontSize;
            text.alignment = align;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(1.2f, -1.2f);
            return text;
        }
    }
}
