using System.ComponentModel;
using System.Windows;
using steamCenter.Services;

namespace steamCenter
{
    public partial class SettingsWindow : Window
    {
        private readonly AppSettingsService _appSettings;
        private readonly UiSettings _originalSettings;
        private UiSettings _draftSettings;
        private bool _isInitializing;
        private bool _saved;

        public SettingsWindow(AppSettingsService appSettings)
        {
            _appSettings = appSettings;
            _originalSettings = _appSettings.GetUiSettings();
            _draftSettings = _originalSettings.Clone();

            InitializeComponent();
            SyncControlsFromDraft();
        }

        private void SyncControlsFromDraft()
        {
            _isInitializing = true;
            try
            {
                ThemeSteamDarkRadio.IsChecked = _draftSettings.Theme == AppThemePreset.SteamDark;
                ThemeMidnightRadio.IsChecked = _draftSettings.Theme == AppThemePreset.Midnight;
                ThemeCyberNeonRadio.IsChecked = _draftSettings.Theme == AppThemePreset.CyberNeon;
                ThemeEmeraldRadio.IsChecked = _draftSettings.Theme == AppThemePreset.Emerald;
                ThemeLightRadio.IsChecked = _draftSettings.Theme == AppThemePreset.Light;

                AccentDefaultRadio.IsChecked = _draftSettings.Accent == AccentPreset.ThemeDefault;
                AccentSteamBlueRadio.IsChecked = _draftSettings.Accent == AccentPreset.SteamBlue;
                AccentCyanRadio.IsChecked = _draftSettings.Accent == AccentPreset.Cyan;
                AccentVioletRadio.IsChecked = _draftSettings.Accent == AccentPreset.Violet;
                AccentEmeraldRadio.IsChecked = _draftSettings.Accent == AccentPreset.Emerald;
                AccentAmberRadio.IsChecked = _draftSettings.Accent == AccentPreset.Amber;
                AccentRoseRadio.IsChecked = _draftSettings.Accent == AccentPreset.Rose;

                EnableTransparencyCheck.IsChecked = _draftSettings.EnableTransparency;
                GlassNoneRadio.IsChecked = _draftSettings.GlassEffect == GlassEffectMode.None;
                GlassAcrylicRadio.IsChecked = _draftSettings.GlassEffect == GlassEffectMode.Acrylic;
                GlassLiquidRadio.IsChecked = _draftSettings.GlassEffect == GlassEffectMode.LiquidGlass;

                int transparencyPct = (int)Math.Round(_draftSettings.TransparencyStrength * 100);
                TransparencySlider.Value = transparencyPct;
                TransparencyValueText.Text = $"{transparencyPct}%";

                int cornerPx = (int)Math.Round(_draftSettings.CornerRadius);
                CornerRadiusSlider.Value = cornerPx;
                CornerRadiusValueText.Text = $"{cornerPx} px";

                LiquidHighlightsCheck.IsChecked = _draftSettings.EnableLiquidHighlights;

                DensityComfortableRadio.IsChecked = _draftSettings.CardDensity == CardDensityMode.Comfortable;
                DensityCompactRadio.IsChecked = _draftSettings.CardDensity == CardDensityMode.Compact;

                int fontPct = (int)Math.Round(_draftSettings.FontScale * 100);
                FontScaleSlider.Value = fontPct;
                FontScaleValueText.Text = $"{fontPct}%";

                ShowAvatarsCheck.IsChecked = _draftSettings.ShowAvatars;
                ShowLastLoginCheck.IsChecked = _draftSettings.ShowLastLogin;
                ShowConfigButtonsCheck.IsChecked = _draftSettings.ShowConfigButtons;
                ShowBadgesCheck.IsChecked = _draftSettings.ShowBadges;

                UpdateDependentStates();
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void UpdateDependentStates()
        {
            bool hasTransparency = EnableTransparencyCheck.IsChecked == true;
            bool hasGlass = _draftSettings.GlassEffect != GlassEffectMode.None;

            TransparencySlider.IsEnabled = hasTransparency || hasGlass;
            TransparencyValueText.Opacity = TransparencySlider.IsEnabled ? 1.0 : 0.45;

            LiquidHighlightsCheck.IsEnabled = hasGlass;
            LiquidHighlightsCheck.Opacity = hasGlass ? 1.0 : 0.50;
        }

        private void ApplyDraftLive()
        {
            UpdateDependentStates();
            ThemeService.Apply(_draftSettings);
        }

        private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            if (ThemeMidnightRadio.IsChecked == true) _draftSettings.Theme = AppThemePreset.Midnight;
            else if (ThemeCyberNeonRadio.IsChecked == true) _draftSettings.Theme = AppThemePreset.CyberNeon;
            else if (ThemeEmeraldRadio.IsChecked == true) _draftSettings.Theme = AppThemePreset.Emerald;
            else if (ThemeLightRadio.IsChecked == true) _draftSettings.Theme = AppThemePreset.Light;
            else _draftSettings.Theme = AppThemePreset.SteamDark;

            ApplyDraftLive();
        }

        private void AccentRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            if (AccentSteamBlueRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.SteamBlue;
            else if (AccentCyanRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.Cyan;
            else if (AccentVioletRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.Violet;
            else if (AccentEmeraldRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.Emerald;
            else if (AccentAmberRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.Amber;
            else if (AccentRoseRadio.IsChecked == true) _draftSettings.Accent = AccentPreset.Rose;
            else _draftSettings.Accent = AccentPreset.ThemeDefault;

            ApplyDraftLive();
        }

        private void TransparencyCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            _draftSettings.EnableTransparency = EnableTransparencyCheck.IsChecked == true;
            ApplyDraftLive();
        }

        private void GlassRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            if (GlassAcrylicRadio.IsChecked == true)
                _draftSettings.GlassEffect = GlassEffectMode.Acrylic;
            else if (GlassLiquidRadio.IsChecked == true)
                _draftSettings.GlassEffect = GlassEffectMode.LiquidGlass;
            else
                _draftSettings.GlassEffect = GlassEffectMode.None;

            // При выборе Акрила или Жидкого стекла автоматически включаем прозрачность,
            // чтобы системное размытие сразу стало заметным.
            if (_draftSettings.GlassEffect != GlassEffectMode.None && !_draftSettings.EnableTransparency)
            {
                _isInitializing = true;
                try
                {
                    _draftSettings.EnableTransparency = true;
                    EnableTransparencyCheck.IsChecked = true;
                }
                finally
                {
                    _isInitializing = false;
                }
            }

            ApplyDraftLive();
        }

        private void TransparencySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TransparencyValueText == null) return;
            int pct = (int)Math.Round(TransparencySlider.Value);
            TransparencyValueText.Text = $"{pct}%";

            if (_isInitializing) return;
            _draftSettings.TransparencyStrength = pct / 100.0;
            ApplyDraftLive();
        }

        private void CornerRadiusSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (CornerRadiusValueText == null) return;
            int px = (int)Math.Round(CornerRadiusSlider.Value);
            CornerRadiusValueText.Text = $"{px} px";

            if (_isInitializing) return;
            _draftSettings.CornerRadius = px;
            ApplyDraftLive();
        }

        private void DensityRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            _draftSettings.CardDensity = DensityCompactRadio.IsChecked == true
                ? CardDensityMode.Compact
                : CardDensityMode.Comfortable;
            ApplyDraftLive();
        }

        private void FontScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (FontScaleValueText == null) return;
            int pct = (int)Math.Round(FontScaleSlider.Value);
            FontScaleValueText.Text = $"{pct}%";

            if (_isInitializing) return;
            _draftSettings.FontScale = pct / 100.0;
            ApplyDraftLive();
        }

        private void OptionCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;

            _draftSettings.EnableLiquidHighlights = LiquidHighlightsCheck.IsChecked == true;
            _draftSettings.ShowAvatars = ShowAvatarsCheck.IsChecked == true;
            _draftSettings.ShowLastLogin = ShowLastLoginCheck.IsChecked == true;
            _draftSettings.ShowConfigButtons = ShowConfigButtonsCheck.IsChecked == true;
            _draftSettings.ShowBadges = ShowBadgesCheck.IsChecked == true;

            ApplyDraftLive();
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            _draftSettings = new UiSettings();
            SyncControlsFromDraft();
            ApplyDraftLive();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            _appSettings.SetUiSettings(_draftSettings);
            ThemeService.Apply(_draftSettings);
            _saved = true;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_saved)
            {
                ThemeService.Apply(_originalSettings);
            }
            base.OnClosing(e);
        }
    }
}
