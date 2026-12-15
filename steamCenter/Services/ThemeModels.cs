using System.Windows.Media;

namespace steamCenter.Services
{
    public enum AppThemePreset
    {
        SteamDark,
        Midnight,
        CyberNeon,
        Emerald,
        Light
    }

    public enum AccentPreset
    {
        ThemeDefault,
        SteamBlue,
        Cyan,
        Violet,
        Emerald,
        Amber,
        Rose
    }

    public enum GlassEffectMode
    {
        None,
        Acrylic,
        LiquidGlass
    }

    public enum CardDensityMode
    {
        Comfortable,
        Compact
    }

    /// <summary>
    /// Настройки внешнего вида, темы, прозрачности и стеклянных эффектов.
    /// </summary>
    public sealed class UiSettings
    {
        public AppThemePreset Theme { get; set; } = AppThemePreset.SteamDark;
        public AccentPreset Accent { get; set; } = AccentPreset.ThemeDefault;
        public bool EnableTransparency { get; set; } = false;
        public GlassEffectMode GlassEffect { get; set; } = GlassEffectMode.None;

        /// <summary>Степень прозрачности (0.10 .. 0.65), где большее значение = прозрачнее.</summary>
        public double TransparencyStrength { get; set; } = 0.28;

        /// <summary>Включает блики, градиентные грани и мягкое свечение (для стекла).</summary>
        public bool EnableLiquidHighlights { get; set; } = true;

        /// <summary>Радиус скругления карточек и панелей (4 .. 18).</summary>
        public double CornerRadius { get; set; } = 10;

        public CardDensityMode CardDensity { get; set; } = CardDensityMode.Comfortable;
        public bool ShowAvatars { get; set; } = true;
        public bool ShowLastLogin { get; set; } = true;
        public bool ShowConfigButtons { get; set; } = true;
        public bool ShowBadges { get; set; } = true;

        /// <summary>Масштаб шрифта интерфейса (0.90 .. 1.15).</summary>
        public double FontScale { get; set; } = 1.0;

        public UiSettings Clone() => new()
        {
            Theme = Theme,
            Accent = Accent,
            EnableTransparency = EnableTransparency,
            GlassEffect = GlassEffect,
            TransparencyStrength = TransparencyStrength,
            EnableLiquidHighlights = EnableLiquidHighlights,
            CornerRadius = CornerRadius,
            CardDensity = CardDensity,
            ShowAvatars = ShowAvatars,
            ShowLastLogin = ShowLastLogin,
            ShowConfigButtons = ShowConfigButtons,
            ShowBadges = ShowBadges,
            FontScale = FontScale
        };

        public void Normalize()
        {
            if (!Enum.IsDefined(Theme)) Theme = AppThemePreset.SteamDark;
            if (!Enum.IsDefined(Accent)) Accent = AccentPreset.ThemeDefault;
            if (!Enum.IsDefined(GlassEffect)) GlassEffect = GlassEffectMode.None;
            if (!Enum.IsDefined(CardDensity)) CardDensity = CardDensityMode.Comfortable;

            TransparencyStrength = Math.Clamp(TransparencyStrength, 0.08, 0.68);
            CornerRadius = Math.Clamp(Math.Round(CornerRadius), 4, 18);
            FontScale = Math.Clamp(Math.Round(FontScale, 2), 0.90, 1.15);
        }
    }

    internal sealed class ThemePalette
    {
        public required bool IsLight { get; init; }
        public required Color WindowBg { get; init; }
        public required Color SurfaceBg { get; init; }
        public required Color PanelBg { get; init; }
        public required Color CardBg { get; init; }
        public required Color CardHoverBg { get; init; }
        public required Color CardSourceBg { get; init; }
        public required Color InputBg { get; init; }
        public required Color PopupBg { get; init; }
        public required Color ButtonBg { get; init; }
        public required Color ButtonHoverBg { get; init; }
        public required Color ButtonPressedBg { get; init; }
        public required Color SecondaryButtonBg { get; init; }
        public required Color ChipBg { get; init; }
        public required Color BorderSubtle { get; init; }
        public required Color BorderHover { get; init; }
        public required Color ScrollThumb { get; init; }
        public required Color ScrollThumbHover { get; init; }
        public required Color AvatarFallback { get; init; }

        public required Color DefaultAccent { get; init; }
        public required Color DefaultAccentHover { get; init; }
        public required Color DefaultHighlight { get; init; }
        public required Color SecondaryGlow { get; init; }

        public required Color TextPrimary { get; init; }
        public required Color TextSecondary { get; init; }
        public required Color TextMuted { get; init; }
        public required Color SuccessGreen { get; init; }
        public required Color SuccessGreenHover { get; init; }
        public required Color SuccessGreenText { get; init; }
        public required Color WarningOrange { get; init; }
        public required Color DangerRed { get; init; }
        public required Color DangerRedHover { get; init; }
        public required Color Gold { get; init; }

        public required Color BadgeBlueBg { get; init; }
        public required Color BadgeBlueBorder { get; init; }
        public required Color BadgeGreenBg { get; init; }
        public required Color BadgeGreenBorder { get; init; }
        public required Color BadgeOrangeBg { get; init; }
        public required Color BadgeOrangeBorder { get; init; }
        public required Color BadgeRedBg { get; init; }
        public required Color BadgeRedBorder { get; init; }
        public required Color BadgeRedText { get; init; }

        private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

        public static ThemePalette ForPreset(AppThemePreset preset) => preset switch
        {
            AppThemePreset.Midnight => new ThemePalette
            {
                IsLight = false,
                WindowBg = C("#090C12"),
                SurfaceBg = C("#101521"),
                PanelBg = C("#0D111A"),
                CardBg = C("#141B29"),
                CardHoverBg = C("#1C2639"),
                CardSourceBg = C("#15273E"),
                InputBg = C("#070A0F"),
                PopupBg = C("#121826"),
                ButtonBg = C("#1E283B"),
                ButtonHoverBg = C("#283650"),
                ButtonPressedBg = C("#314261"),
                SecondaryButtonBg = C("#18293E"),
                ChipBg = C("#141B29"),
                BorderSubtle = C("#232E42"),
                BorderHover = C("#374A6B"),
                ScrollThumb = C("#2C3B54"),
                ScrollThumbHover = C("#435A80"),
                AvatarFallback = C("#202D42"),
                DefaultAccent = C("#38BDF8"),
                DefaultAccentHover = C("#56CCF9"),
                DefaultHighlight = C("#7DD3FC"),
                SecondaryGlow = C("#6366F1"),
                TextPrimary = C("#F8FAFC"),
                TextSecondary = C("#94A3B8"),
                TextMuted = C("#64748B"),
                SuccessGreen = C("#5C7E10"),
                SuccessGreenHover = C("#6E9614"),
                SuccessGreenText = C("#8BC34A"),
                WarningOrange = C("#F59E0B"),
                DangerRed = C("#E53935"),
                DangerRedHover = C("#F44336"),
                Gold = C("#FBBF24"),
                BadgeBlueBg = C("#14304D"),
                BadgeBlueBorder = C("#285E91"),
                BadgeGreenBg = C("#1A2E14"),
                BadgeGreenBorder = C("#386320"),
                BadgeOrangeBg = C("#36250E"),
                BadgeOrangeBorder = C("#734C14"),
                BadgeRedBg = C("#3A1518"),
                BadgeRedBorder = C("#9E2828"),
                BadgeRedText = C("#FCA5A5")
            },
            AppThemePreset.CyberNeon => new ThemePalette
            {
                IsLight = false,
                WindowBg = C("#100C1C"),
                SurfaceBg = C("#18132B"),
                PanelBg = C("#130E22"),
                CardBg = C("#1E1736"),
                CardHoverBg = C("#282047"),
                CardSourceBg = C("#251D4B"),
                InputBg = C("#0B0814"),
                PopupBg = C("#1B1430"),
                ButtonBg = C("#2A214A"),
                ButtonHoverBg = C("#372C61"),
                ButtonPressedBg = C("#453778"),
                SecondaryButtonBg = C("#261D47"),
                ChipBg = C("#1C1533"),
                BorderSubtle = C("#372A5E"),
                BorderHover = C("#5A4599"),
                ScrollThumb = C("#443573"),
                ScrollThumbHover = C("#604CA1"),
                AvatarFallback = C("#2F2454"),
                DefaultAccent = C("#A855F7"),
                DefaultAccentHover = C("#C084FC"),
                DefaultHighlight = C("#22D3EE"),
                SecondaryGlow = C("#EC4899"),
                TextPrimary = C("#F5F3FF"),
                TextSecondary = C("#C4B5FD"),
                TextMuted = C("#8575B0"),
                SuccessGreen = C("#4D7C0F"),
                SuccessGreenHover = C("#65A30D"),
                SuccessGreenText = C("#A3E635"),
                WarningOrange = C("#F59E0B"),
                DangerRed = C("#E11D48"),
                DangerRedHover = C("#F43F5E"),
                Gold = C("#FBBF24"),
                BadgeBlueBg = C("#1D2E4D"),
                BadgeBlueBorder = C("#2C6C9E"),
                BadgeGreenBg = C("#1D3014"),
                BadgeGreenBorder = C("#3D6B22"),
                BadgeOrangeBg = C("#3B2611"),
                BadgeOrangeBorder = C("#7D5016"),
                BadgeRedBg = C("#3F1424"),
                BadgeRedBorder = C("#A8244A"),
                BadgeRedText = C("#FDA4AF")
            },
            AppThemePreset.Emerald => new ThemePalette
            {
                IsLight = false,
                WindowBg = C("#0D1615"),
                SurfaceBg = C("#132220"),
                PanelBg = C("#101B1A"),
                CardBg = C("#172B28"),
                CardHoverBg = C("#1F3834"),
                CardSourceBg = C("#173B35"),
                InputBg = C("#091110"),
                PopupBg = C("#152623"),
                ButtonBg = C("#1F3834"),
                ButtonHoverBg = C("#2A4A45"),
                ButtonPressedBg = C("#355C56"),
                SecondaryButtonBg = C("#1A3531"),
                ChipBg = C("#162825"),
                BorderSubtle = C("#26443F"),
                BorderHover = C("#3B6961"),
                ScrollThumb = C("#2E524C"),
                ScrollThumbHover = C("#44786F"),
                AvatarFallback = C("#21403B"),
                DefaultAccent = C("#10B981"),
                DefaultAccentHover = C("#34D399"),
                DefaultHighlight = C("#5EEAD4"),
                SecondaryGlow = C("#0EA5E9"),
                TextPrimary = C("#ECFDF5"),
                TextSecondary = C("#99BDB5"),
                TextMuted = C("#62857D"),
                SuccessGreen = C("#059669"),
                SuccessGreenHover = C("#10B981"),
                SuccessGreenText = C("#6EE7B7"),
                WarningOrange = C("#F59E0B"),
                DangerRed = C("#DC2626"),
                DangerRedHover = C("#EF4444"),
                Gold = C("#FBBF24"),
                BadgeBlueBg = C("#15353B"),
                BadgeBlueBorder = C("#266B6E"),
                BadgeGreenBg = C("#143325"),
                BadgeGreenBorder = C("#266E4C"),
                BadgeOrangeBg = C("#382811"),
                BadgeOrangeBorder = C("#755118"),
                BadgeRedBg = C("#3D1719"),
                BadgeRedBorder = C("#A32A29"),
                BadgeRedText = C("#FCA5A5")
            },
            AppThemePreset.Light => new ThemePalette
            {
                IsLight = true,
                WindowBg = C("#E8EEF6"),
                SurfaceBg = C("#F4F7FC"),
                PanelBg = C("#DEE6F1"),
                CardBg = C("#FFFFFF"),
                CardHoverBg = C("#F7FAFF"),
                CardSourceBg = C("#E8F3FF"),
                InputBg = C("#FFFFFF"),
                PopupBg = C("#FFFFFF"),
                ButtonBg = C("#E2E8F0"),
                ButtonHoverBg = C("#D3DCE8"),
                ButtonPressedBg = C("#C2CEE0"),
                SecondaryButtonBg = C("#E0EFFC"),
                ChipBg = C("#EDF2F7"),
                BorderSubtle = C("#CBD5E1"),
                BorderHover = C("#94A3B8"),
                ScrollThumb = C("#B8C4D4"),
                ScrollThumbHover = C("#94A3B8"),
                AvatarFallback = C("#DBEAFE"),
                DefaultAccent = C("#0284C7"),
                DefaultAccentHover = C("#0EA5E9"),
                DefaultHighlight = C("#0369A1"),
                SecondaryGlow = C("#38BDF8"),
                TextPrimary = C("#0F172A"),
                TextSecondary = C("#475569"),
                TextMuted = C("#64748B"),
                SuccessGreen = C("#16A34A"),
                SuccessGreenHover = C("#22C55E"),
                SuccessGreenText = C("#15803D"),
                WarningOrange = C("#B45309"),
                DangerRed = C("#DC2626"),
                DangerRedHover = C("#EF4444"),
                Gold = C("#B45309"),
                BadgeBlueBg = C("#E0F2FE"),
                BadgeBlueBorder = C("#7DD3FC"),
                BadgeGreenBg = C("#DCFCE7"),
                BadgeGreenBorder = C("#86EFAC"),
                BadgeOrangeBg = C("#FEF3C7"),
                BadgeOrangeBorder = C("#FCD34D"),
                BadgeRedBg = C("#FEE2E2"),
                BadgeRedBorder = C("#FCA5A5"),
                BadgeRedText = C("#B91C1C")
            },
            _ => new ThemePalette
            {
                IsLight = false,
                WindowBg = C("#111823"),
                SurfaceBg = C("#182230"),
                PanelBg = C("#141C27"),
                CardBg = C("#1D2A3B"),
                CardHoverBg = C("#24354B"),
                CardSourceBg = C("#1D334A"),
                InputBg = C("#0F151E"),
                PopupBg = C("#1B2738"),
                ButtonBg = C("#253449"),
                ButtonHoverBg = C("#2D415A"),
                ButtonPressedBg = C("#364E6B"),
                SecondaryButtonBg = C("#1F344B"),
                ChipBg = C("#1B2636"),
                BorderSubtle = C("#2B3D54"),
                BorderHover = C("#3E5879"),
                ScrollThumb = C("#334863"),
                ScrollThumbHover = C("#4C6B91"),
                AvatarFallback = C("#2B425B"),
                DefaultAccent = C("#1A9FFF"),
                DefaultAccentHover = C("#38AEFF"),
                DefaultHighlight = C("#66C0F4"),
                SecondaryGlow = C("#3B82F6"),
                TextPrimary = C("#F1F5F9"),
                TextSecondary = C("#94A3B8"),
                TextMuted = C("#64748B"),
                SuccessGreen = C("#5C7E10"),
                SuccessGreenHover = C("#6E9614"),
                SuccessGreenText = C("#8BC34A"),
                WarningOrange = C("#F59E0B"),
                DangerRed = C("#E53935"),
                DangerRedHover = C("#F44336"),
                Gold = C("#FBBF24"),
                BadgeBlueBg = C("#163E62"),
                BadgeBlueBorder = C("#2C74B3"),
                BadgeGreenBg = C("#1E3315"),
                BadgeGreenBorder = C("#3D6622"),
                BadgeOrangeBg = C("#3B2A11"),
                BadgeOrangeBorder = C("#785216"),
                BadgeRedBg = C("#3D1719"),
                BadgeRedBorder = C("#A32A29"),
                BadgeRedText = C("#FCA5A5")
            }
        };

        public static (Color Accent, Color AccentHover, Color Highlight) ResolveAccent(ThemePalette palette, AccentPreset accent)
        {
            return accent switch
            {
                AccentPreset.SteamBlue => palette.IsLight
                    ? (C("#0284C7"), C("#0EA5E9"), C("#0369A1"))
                    : (C("#1A9FFF"), C("#38AEFF"), C("#66C0F4")),
                AccentPreset.Cyan => palette.IsLight
                    ? (C("#0891B2"), C("#06B6D4"), C("#0E7490"))
                    : (C("#06B6D4"), C("#22D3EE"), C("#67E8F9")),
                AccentPreset.Violet => palette.IsLight
                    ? (C("#7C3AED"), C("#8B5CF6"), C("#6D28D9"))
                    : (C("#8B5CF6"), C("#A78BFA"), C("#C4B5FD")),
                AccentPreset.Emerald => palette.IsLight
                    ? (C("#059669"), C("#10B981"), C("#047857"))
                    : (C("#10B981"), C("#34D399"), C("#6EE7B7")),
                AccentPreset.Amber => palette.IsLight
                    ? (C("#D97706"), C("#F59E0B"), C("#B45309"))
                    : (C("#F59E0B"), C("#FBBF24"), C("#FCD34D")),
                AccentPreset.Rose => palette.IsLight
                    ? (C("#E11D48"), C("#F43F5E"), C("#BE123C"))
                    : (C("#F43F5E"), C("#FB7185"), C("#FDA4AF")),
                _ => (palette.DefaultAccent, palette.DefaultAccentHover, palette.DefaultHighlight)
            };
        }
    }
}
