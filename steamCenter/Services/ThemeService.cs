using System.Windows;
using System.Windows.Media;

namespace steamCenter.Services
{
    /// <summary>
    /// Применяет тему, акцент, прозрачность, эффекты акрила и жидкого стекла,
    /// а также настройки плотности/видимости элементов интерфейса ко всем окнам.
    /// </summary>
    public static class ThemeService
    {
        public static UiSettings CurrentSettings { get; private set; } = new();
        public static bool CurrentIsLightTheme { get; private set; }
        public static Color CurrentWindowTintColor { get; private set; } = Color.FromRgb(17, 24, 35);

        public static event Action<UiSettings>? ThemeApplied;

        public static void Apply(UiSettings settings)
        {
            if (settings == null) return;

            var normalized = settings.Clone();
            normalized.Normalize();
            CurrentSettings = normalized;

            var palette = ThemePalette.ForPreset(normalized.Theme);
            var (accent, accentHover, highlight) = ThemePalette.ResolveAccent(palette, normalized.Accent);

            CurrentIsLightTheme = palette.IsLight;
            CurrentWindowTintColor = palette.WindowBg;

            var res = Application.Current?.Resources;
            if (res == null) return;

            bool isTranslucent = normalized.EnableTransparency || normalized.GlassEffect != GlassEffectMode.None;
            bool isAcrylic = normalized.GlassEffect == GlassEffectMode.Acrylic;
            bool isLiquid = normalized.GlassEffect == GlassEffectMode.LiquidGlass;
            bool liquidSheen = isLiquid && normalized.EnableLiquidHighlights;

            // Рассчитываем альфа-коэффициенты так, чтобы фон просвечивал, а карточки и текст оставались контрастными.
            double strength = normalized.EnableTransparency
                ? normalized.TransparencyStrength
                : (normalized.GlassEffect != GlassEffectMode.None ? 0.18 : 0.0);

            double windowAlpha = isTranslucent
                ? Math.Clamp(1.0 - strength * (isLiquid ? 1.15 : 1.02), 0.24, 0.94)
                : 1.0;

            double surfaceAlpha = isTranslucent
                ? Math.Clamp(windowAlpha + (isLiquid ? 0.04 : 0.08), 0.30, 0.95)
                : 1.0;

            double panelAlpha = isTranslucent
                ? Math.Clamp(windowAlpha * 0.88, 0.20, 0.90)
                : 1.0;

            double cardAlpha = isTranslucent
                ? Math.Clamp(windowAlpha + (isLiquid ? 0.06 : 0.14), 0.36, 0.96)
                : 1.0;

            double cardHoverAlpha = isTranslucent
                ? Math.Clamp(cardAlpha + 0.10, 0.44, 0.98)
                : 1.0;

            double popupAlpha = isTranslucent
                ? Math.Clamp(Math.Max(windowAlpha + 0.18, 0.86), 0.84, 0.98)
                : 1.0;

            double inputAlpha = isTranslucent
                ? Math.Clamp(Math.Max(windowAlpha + 0.08, 0.72), 0.65, 0.96)
                : 1.0;

            // ---- Основные фоны ----
            SetResource(res, "WindowBgBrush", CreateBrush(WithAlpha(palette.WindowBg, windowAlpha)));

            SetResource(res, "SurfaceBgBrush", isLiquid
                ? CreateGlassGradient(palette.SurfaceBg, surfaceAlpha, palette.IsLight, boost: 0.12)
                : CreateBrush(WithAlpha(palette.SurfaceBg, surfaceAlpha)));

            SetResource(res, "PanelBgBrush", isLiquid
                ? CreateGlassGradient(palette.PanelBg, panelAlpha, palette.IsLight, boost: 0.08)
                : CreateBrush(WithAlpha(palette.PanelBg, panelAlpha)));

            SetResource(res, "CardBgBrush", isLiquid
                ? CreateGlassGradient(palette.CardBg, cardAlpha, palette.IsLight, boost: 0.14)
                : CreateBrush(WithAlpha(palette.CardBg, cardAlpha)));

            SetResource(res, "CardHoverBgBrush", isLiquid
                ? CreateGlassGradient(palette.CardHoverBg, cardHoverAlpha, palette.IsLight, boost: 0.18)
                : CreateBrush(WithAlpha(palette.CardHoverBg, cardHoverAlpha)));

            SetResource(res, "CardSourceBgBrush", isLiquid
                ? CreateGlassGradient(Blend(palette.CardSourceBg, accent, 0.18), Math.Min(0.96, cardAlpha + 0.08), palette.IsLight, boost: 0.16)
                : CreateBrush(WithAlpha(Blend(palette.CardSourceBg, accent, 0.14), Math.Min(0.98, cardAlpha + 0.06))));

            SetResource(res, "InputBgBrush", CreateBrush(WithAlpha(palette.InputBg, inputAlpha)));
            SetResource(res, "PopupBgBrush", CreateBrush(WithAlpha(palette.PopupBg, popupAlpha)));

            // ---- Кнопки и чипы ----
            double btnAlpha = isTranslucent ? Math.Clamp(cardAlpha + 0.06, 0.45, 0.96) : 1.0;
            SetResource(res, "ButtonBgBrush", isLiquid
                ? CreateGlassGradient(palette.ButtonBg, btnAlpha, palette.IsLight, boost: 0.14)
                : CreateBrush(WithAlpha(palette.ButtonBg, btnAlpha)));

            SetResource(res, "ButtonHoverBgBrush", isLiquid
                ? CreateGlassGradient(palette.ButtonHoverBg, Math.Min(0.98, btnAlpha + 0.10), palette.IsLight, boost: 0.18)
                : CreateBrush(WithAlpha(palette.ButtonHoverBg, Math.Min(0.98, btnAlpha + 0.08))));

            SetResource(res, "ButtonPressedBgBrush", CreateBrush(WithAlpha(palette.ButtonPressedBg, Math.Min(0.98, btnAlpha + 0.10))));
            SetResource(res, "SecondaryButtonBgBrush", isLiquid
                ? CreateGlassGradient(Blend(palette.SecondaryButtonBg, accent, 0.15), btnAlpha, palette.IsLight, boost: 0.14)
                : CreateBrush(WithAlpha(Blend(palette.SecondaryButtonBg, accent, 0.10), btnAlpha)));

            SetResource(res, "ChipBgBrush", isLiquid
                ? CreateGlassGradient(palette.ChipBg, btnAlpha, palette.IsLight, boost: 0.12)
                : CreateBrush(WithAlpha(palette.ChipBg, btnAlpha)));

            SetResource(res, "ChipSelectedBgBrush", isLiquid
                ? CreateGlassGradient(Blend(palette.CardSourceBg, accent, 0.34), Math.Min(0.95, btnAlpha + 0.12), palette.IsLight, boost: 0.16)
                : CreateBrush(WithAlpha(Blend(palette.CardSourceBg, accent, 0.25), Math.Min(0.96, btnAlpha + 0.10))));

            // ---- Границы и блики Френеля для жидкого стекла / акрила ----
            if (liquidSheen)
            {
                SetResource(res, "BorderSubtleBrush", CreateFresnelBorder(palette.BorderSubtle, accent, palette.IsLight, strong: false));
                SetResource(res, "BorderHoverBrush", CreateFresnelBorder(palette.BorderHover, highlight, palette.IsLight, strong: true));
            }
            else if (isAcrylic && normalized.EnableLiquidHighlights)
            {
                var acrylicBorder = palette.IsLight
                    ? Blend(palette.BorderSubtle, Colors.White, 0.35)
                    : Blend(palette.BorderSubtle, Colors.White, 0.12);
                SetResource(res, "BorderSubtleBrush", CreateBrush(WithAlpha(acrylicBorder, 0.78)));
                SetResource(res, "BorderHoverBrush", CreateBrush(WithAlpha(palette.BorderHover, 0.90)));
            }
            else
            {
                SetResource(res, "BorderSubtleBrush", CreateBrush(palette.BorderSubtle));
                SetResource(res, "BorderHoverBrush", CreateBrush(palette.BorderHover));
            }

            // ---- Свечение и блики в фоне окна ----
            bool showGlow = normalized.EnableLiquidHighlights && (isLiquid || isAcrylic);
            SetResource(res, "WindowGlowVisibility", showGlow ? Visibility.Visible : Visibility.Collapsed);

            if (showGlow)
            {
                double topOpacity = isLiquid ? (palette.IsLight ? 0.20 : 0.22) : (palette.IsLight ? 0.08 : 0.09);
                double botOpacity = isLiquid ? (palette.IsLight ? 0.16 : 0.18) : (palette.IsLight ? 0.06 : 0.07);

                SetResource(res, "WindowGlowTopBrush", CreateRadialGlow(accent, topOpacity));
                SetResource(res, "WindowGlowBottomBrush", CreateRadialGlow(palette.SecondaryGlow, botOpacity));
                SetResource(res, "WindowTopSpecularBrush", CreateSpecularLine(palette.IsLight, isLiquid ? 0.55 : 0.25));
            }
            else
            {
                SetResource(res, "WindowGlowTopBrush", Brushes.Transparent);
                SetResource(res, "WindowGlowBottomBrush", Brushes.Transparent);
                SetResource(res, "WindowTopSpecularBrush", Brushes.Transparent);
            }

            // ---- Акцент и семантические цвета ----
            SetResource(res, "SteamBlueBrush", CreateBrush(highlight));
            SetResource(res, "AccentBlueBrush", CreateBrush(accent));
            SetResource(res, "AccentBlueHoverBrush", CreateBrush(accentHover));

            SetResource(res, "SuccessGreenBrush", CreateBrush(palette.SuccessGreen));
            SetResource(res, "SuccessGreenHoverBrush", CreateBrush(palette.SuccessGreenHover));
            SetResource(res, "SuccessGreenTextBrush", CreateBrush(palette.SuccessGreenText));
            SetResource(res, "WarningOrangeBrush", CreateBrush(palette.WarningOrange));
            SetResource(res, "DangerRedBrush", CreateBrush(palette.DangerRed));
            SetResource(res, "DangerRedHoverBrush", CreateBrush(palette.DangerRedHover));
            SetResource(res, "GoldBrush", CreateBrush(palette.Gold));

            SetResource(res, "TextPrimaryBrush", CreateBrush(palette.TextPrimary));
            SetResource(res, "TextSecondaryBrush", CreateBrush(palette.TextSecondary));
            SetResource(res, "TextMutedBrush", CreateBrush(palette.TextMuted));

            SetResource(res, "ScrollThumbBrush", CreateBrush(WithAlpha(palette.ScrollThumb, isTranslucent ? 0.78 : 1.0)));
            SetResource(res, "ScrollThumbHoverBrush", CreateBrush(palette.ScrollThumbHover));
            SetResource(res, "AvatarFallbackBrush", CreateBrush(WithAlpha(palette.AvatarFallback, isTranslucent ? 0.85 : 1.0)));

            // ---- Бейджи ----
            double badgeAlpha = isTranslucent ? 0.84 : 1.0;
            SetResource(res, "BadgeBlueBgBrush", CreateBrush(WithAlpha(Blend(palette.BadgeBlueBg, accent, 0.14), badgeAlpha)));
            SetResource(res, "BadgeBlueBorderBrush", CreateBrush(WithAlpha(Blend(palette.BadgeBlueBorder, accent, 0.25), badgeAlpha)));
            SetResource(res, "BadgeGreenBgBrush", CreateBrush(WithAlpha(palette.BadgeGreenBg, badgeAlpha)));
            SetResource(res, "BadgeGreenBorderBrush", CreateBrush(WithAlpha(palette.BadgeGreenBorder, badgeAlpha)));
            SetResource(res, "BadgeOrangeBgBrush", CreateBrush(WithAlpha(palette.BadgeOrangeBg, badgeAlpha)));
            SetResource(res, "BadgeOrangeBorderBrush", CreateBrush(WithAlpha(palette.BadgeOrangeBorder, badgeAlpha)));
            SetResource(res, "BadgeRedBgBrush", CreateBrush(WithAlpha(palette.BadgeRedBg, badgeAlpha)));
            SetResource(res, "BadgeRedBorderBrush", CreateBrush(WithAlpha(palette.BadgeRedBorder, badgeAlpha)));
            SetResource(res, "BadgeRedTextBrush", CreateBrush(palette.BadgeRedText));

            // ---- Геометрия и плотность интерфейса ----
            double baseRadius = normalized.CornerRadius;
            double controlRadius = Math.Clamp(Math.Round(baseRadius * 0.7), 3, 14);
            double chipRadius = Math.Clamp(Math.Round(baseRadius * 1.4), 6, 22);

            SetResource(res, "PanelCornerRadius", new CornerRadius(baseRadius));
            SetResource(res, "CardCornerRadius", new CornerRadius(baseRadius));
            SetResource(res, "ControlCornerRadius", new CornerRadius(controlRadius));
            SetResource(res, "ChipCornerRadius", new CornerRadius(chipRadius));

            bool compact = normalized.CardDensity == CardDensityMode.Compact;
            SetResource(res, "CardPadding", compact ? new Thickness(8, 6, 10, 6) : new Thickness(10, 10, 12, 10));
            SetResource(res, "CardItemMargin", compact ? new Thickness(0, 0, 0, 5) : new Thickness(0, 0, 0, 8));
            SetResource(res, "AvatarSize", compact ? 38.0 : 52.0);
            SetResource(res, "ActionBtnHeight", compact ? 36.0 : 44.0);

            // ---- Видимость элементов карточки ----
            SetResource(res, "UiAvatarVisibility", normalized.ShowAvatars ? Visibility.Visible : Visibility.Collapsed);
            SetResource(res, "UiLastLoginVisibility", normalized.ShowLastLogin ? Visibility.Visible : Visibility.Collapsed);
            SetResource(res, "UiConfigButtonsVisibility", normalized.ShowConfigButtons ? Visibility.Visible : Visibility.Collapsed);
            SetResource(res, "UiBadgesVisibility", normalized.ShowBadges ? Visibility.Visible : Visibility.Collapsed);

            // ---- Масштаб шрифта ----
            double fs = normalized.FontScale;
            SetResource(res, "CardTitleFontSize", Math.Round(14.5 * fs, 1));
            SetResource(res, "BodyFontSize", Math.Round(12.5 * fs, 1));
            SetResource(res, "SmallFontSize", Math.Round(11.5 * fs, 1));
            SetResource(res, "MicroFontSize", Math.Round(10.0 * fs, 1));

            // Применяем системные эффекты ко всем открытым окнам, использующим нашу рамку.
            if (Application.Current != null)
            {
                foreach (Window window in Application.Current.Windows)
                {
                    if (WindowBackdropService.GetEnableAutoBackdrop(window))
                    {
                        WindowBackdropService.ApplyToWindow(window, normalized, palette.IsLight, palette.WindowBg);
                    }
                }
            }

            ThemeApplied?.Invoke(normalized);
        }

        private static void SetResource(ResourceDictionary res, string key, object value)
        {
            res[key] = value;
        }

        private static Color WithAlpha(Color c, double alpha01)
        {
            byte a = (byte)Math.Clamp(Math.Round(alpha01 * 255.0), 0, 255);
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private static Color Blend(Color a, Color b, double amountB)
        {
            double t = Math.Clamp(amountB, 0, 1);
            return Color.FromArgb(
                a.A,
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        private static SolidColorBrush CreateBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush CreateGlassGradient(Color baseColor, double alpha, bool isLight, double boost)
        {
            Color sheenColor = isLight
                ? Blend(baseColor, Colors.White, Math.Min(0.85, boost * 3.5))
                : Blend(baseColor, Colors.White, boost);
            Color deepColor = isLight
                ? Blend(baseColor, Color.FromRgb(203, 213, 225), 0.14)
                : Blend(baseColor, Colors.Black, 0.16);

            var top = WithAlpha(sheenColor, Math.Min(0.98, alpha + (isLight ? 0.08 : 0.06)));
            var mid = WithAlpha(baseColor, alpha);
            var bot = WithAlpha(deepColor, Math.Max(0.18, alpha - 0.04));

            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop(top, 0.0));
            brush.GradientStops.Add(new GradientStop(mid, 0.48));
            brush.GradientStops.Add(new GradientStop(bot, 1.0));
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush CreateFresnelBorder(Color baseBorder, Color accent, bool isLight, bool strong)
        {
            Color topLeft = isLight
                ? Color.FromArgb(strong ? (byte)235 : (byte)205, 255, 255, 255)
                : WithAlpha(Blend(Colors.White, accent, strong ? 0.45 : 0.20), strong ? 0.52 : 0.36);

            Color mid = WithAlpha(Blend(baseBorder, accent, strong ? 0.35 : 0.10), strong ? 0.55 : 0.34);

            Color bottomRight = isLight
                ? WithAlpha(Blend(baseBorder, accent, strong ? 0.30 : 0.0), strong ? 0.65 : 0.42)
                : WithAlpha(Blend(Colors.White, accent, strong ? 0.35 : 0.15), strong ? 0.30 : 0.18);

            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop(topLeft, 0.0));
            brush.GradientStops.Add(new GradientStop(mid, 0.48));
            brush.GradientStops.Add(new GradientStop(bottomRight, 1.0));
            brush.Freeze();
            return brush;
        }

        private static RadialGradientBrush CreateRadialGlow(Color color, double maxOpacity)
        {
            var brush = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            brush.GradientStops.Add(new GradientStop(WithAlpha(color, maxOpacity), 0.0));
            brush.GradientStops.Add(new GradientStop(WithAlpha(color, maxOpacity * 0.42), 0.5));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0));
            brush.Freeze();
            return brush;
        }

        private static LinearGradientBrush CreateSpecularLine(bool isLight, double maxOpacity)
        {
            var c = isLight ? Colors.White : Color.FromRgb(220, 240, 255);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0)
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.0));
            brush.GradientStops.Add(new GradientStop(WithAlpha(c, maxOpacity), 0.25));
            brush.GradientStops.Add(new GradientStop(WithAlpha(c, maxOpacity * 0.85), 0.55));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1.0));
            brush.Freeze();
            return brush;
        }
    }
}
