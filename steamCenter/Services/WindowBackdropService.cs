using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace steamCenter.Services
{
    /// <summary>
    /// Управляет системными эффектами окна (прозрачность, DWM Acrylic, Liquid Glass, тёмный/светлый режим рамки)
    /// на Windows 10 и Windows 11.
    /// </summary>
    public static class WindowBackdropService
    {
        private static readonly ConditionalWeakTable<Window, BackdropState> AttachedWindows = new();

        private sealed class BackdropState
        {
            public UiSettings Settings { get; set; } = new();
            public bool IsLight { get; set; }
            public Color TintColor { get; set; }
            public bool Hooked { get; set; }
        }

        // DWM attributes
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        private const int DWMWCP_DEFAULT = 0;
        private const int DWMWCP_ROUND = 2;

        private const int DWMSBT_AUTO = 0;
        private const int DWMSBT_NONE = 1;
        private const int DWMSBT_MAINWINDOW = 2;      // Mica
        private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

        // Windows 10 SetWindowCompositionAttribute
        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_DISABLED = 0;
        private const int ACCENT_ENABLE_BLURBEHIND = 3;
        private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

        [StructLayout(LayoutKind.Sequential)]
        private struct MARGINS
        {
            public int cxLeftWidth;
            public int cxRightWidth;
            public int cyTopHeight;
            public int cyBottomHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        /// <summary>
        /// Привязанный флаг для XAML-стиля окна: автоматически применяет текущую тему/эффекты при создании окна.
        /// </summary>
        public static readonly DependencyProperty EnableAutoBackdropProperty =
            DependencyProperty.RegisterAttached(
                "EnableAutoBackdrop",
                typeof(bool),
                typeof(WindowBackdropService),
                new PropertyMetadata(false, OnEnableAutoBackdropChanged));

        public static bool GetEnableAutoBackdrop(DependencyObject obj) => (bool)obj.GetValue(EnableAutoBackdropProperty);
        public static void SetEnableAutoBackdrop(DependencyObject obj, bool value) => obj.SetValue(EnableAutoBackdropProperty, value);

        private static void OnEnableAutoBackdropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is Window window && (bool)e.NewValue)
            {
                ApplyToWindow(window, ThemeService.CurrentSettings, ThemeService.CurrentIsLightTheme, ThemeService.CurrentWindowTintColor);
            }
        }

        public static void ApplyToWindow(Window window, UiSettings settings, bool isLightTheme, Color tintColor)
        {
            if (window == null) return;

            var state = AttachedWindows.GetOrCreateValue(window);
            state.Settings = settings.Clone();
            state.IsLight = isLightTheme;
            state.TintColor = tintColor;

            bool wantsTranslucent = settings.EnableTransparency || settings.GlassEffect != GlassEffectMode.None;

            // Обновляем WindowChrome: GlassFrameThickness=-1 нужен для композиции прозрачности и DWM-размытия.
            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                CaptionHeight = 34,
                ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = wantsTranslucent ? new Thickness(-1) : new Thickness(0),
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });

            if (!state.Hooked)
            {
                state.Hooked = true;
                window.SourceInitialized += (_, _) =>
                {
                    if (AttachedWindows.TryGetValue(window, out var latest))
                        ApplyNativeBackdrop(window, latest.Settings, latest.IsLight, latest.TintColor);
                };
            }

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                ApplyNativeBackdrop(window, state.Settings, state.IsLight, state.TintColor);
            }
        }

        private static void ApplyNativeBackdrop(Window window, UiSettings settings, bool isLightTheme, Color tintColor)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            bool wantsTranslucent = settings.EnableTransparency || settings.GlassEffect != GlassEffectMode.None;

            try
            {
                if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is HwndTarget target)
                {
                    target.BackgroundColor = wantsTranslucent
                        ? Colors.Transparent
                        : Color.FromRgb(tintColor.R, tintColor.G, tintColor.B);
                }

                // Тёмная или светлая системная тема рамки/теней.
                int useDarkMode = isLightTheme ? 0 : 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int));

                // Скругление углов на Windows 11.
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                {
                    int cornerPref = DWMWCP_ROUND;
                    DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));
                }

                // Расширяем или убираем стеклянную область DWM.
                var margins = wantsTranslucent
                    ? new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 }
                    : new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 0 };
                DwmExtendFrameIntoClientArea(hwnd, ref margins);

                bool wantsBlur = settings.GlassEffect is GlassEffectMode.Acrylic or GlassEffectMode.LiquidGlass;

                // На Windows 11 22H2+ (build 22621+) используем нативный DWM SystemBackdrop.
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
                {
                    SetAccentPolicy(hwnd, ACCENT_DISABLED, 0);

                    int backdropType = wantsBlur ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
                    DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdropType, sizeof(int));
                }
                else
                {
                    // Windows 10 / ранние сборки Win11: fallback через SetWindowCompositionAttribute.
                    if (wantsBlur)
                    {
                        // Формат ABGR; минимальная альфа 0x01 нужна, чтобы DWM включил blur, а основной оттенок рисует WPF.
                        uint abgr = (0x01u << 24) | ((uint)tintColor.B << 16) | ((uint)tintColor.G << 8) | tintColor.R;
                        int hr = SetAccentPolicy(hwnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, abgr);
                        if (hr == 0)
                            SetAccentPolicy(hwnd, ACCENT_ENABLE_BLURBEHIND, 0);
                    }
                    else
                    {
                        SetAccentPolicy(hwnd, ACCENT_DISABLED, 0);
                    }
                }
            }
            catch
            {
                // На неподдерживаемых конфигурациях (например, RDP / отключённый DWM) остаётся WPF-композиция.
            }
        }

        private static int SetAccentPolicy(IntPtr hwnd, int accentState, uint gradientColor)
        {
            var accent = new AccentPolicy
            {
                AccentState = accentState,
                AccentFlags = accentState == ACCENT_DISABLED ? 0 : 2,
                GradientColor = gradientColor,
                AnimationId = 0
            };

            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = ptr,
                    SizeOfData = size
                };
                return SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }
}
