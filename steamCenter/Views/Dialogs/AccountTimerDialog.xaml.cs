using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using steamCenter.Services;

namespace steamCenter
{
    public partial class AccountTimerDialog : Window
    {
        private sealed class GroupComboOption
        {
            public string Id { get; init; } = "";
            public string Name { get; init; } = "";
            public Brush ColorBrush { get; init; } = Brushes.Gray;
        }

        private readonly AccountGroupsService _groupsService;
        private readonly IReadOnlyList<string> _knownLogins;
        private readonly bool _hasExistingTimer;
        private bool _isInitializing;

        public AccountTimerConfig? ResultTimer { get; private set; }
        public bool TimerRemoved { get; private set; }
        public bool GroupsModified { get; private set; }

        public AccountTimerDialog(
            SteamAccount account,
            AccountGroupsService groupsService,
            IEnumerable<string> knownLogins,
            AccountTimerConfig? existingTimer)
        {
            _groupsService = groupsService;
            _knownLogins = knownLogins.ToList();
            _hasExistingTimer = existingTimer != null && existingTimer.IsActive;

            InitializeComponent();

            AccountSubtitleText.Text = string.IsNullOrWhiteSpace(account.PersonaName) ||
                                       string.Equals(account.PersonaName, account.AccountName, StringComparison.OrdinalIgnoreCase)
                ? $"Аккаунт: {account.AccountName}"
                : $"Аккаунт: {account.PersonaName} ({account.AccountName})";

            _isInitializing = true;
            try
            {
                LoadGroupOptions(existingTimer?.ChangeGroup == true ? existingTimer.TargetGroupId : account.GroupId);

                if (_hasExistingTimer && existingTimer != null)
                {
                    DeleteTimerBtn.Visibility = Visibility.Visible;

                    var remaining = existingTimer.TriggerAtUtc - DateTime.UtcNow;
                    if (remaining < TimeSpan.Zero) remaining = TimeSpan.FromMinutes(1);

                    DaysBox.Text = ((int)remaining.TotalDays).ToString();
                    HoursBox.Text = remaining.Hours.ToString();
                    MinutesBox.Text = remaining.Minutes.ToString();

                    var localTrigger = existingTimer.TriggerAtUtc.ToLocalTime();
                    TargetDateBox.Text = localTrigger.ToString("dd.MM.yyyy");
                    TargetTimeBox.Text = localTrigger.ToString("HH:mm");

                    ChangeGroupCheck.IsChecked = existingTimer.ChangeGroup;
                    ChangeDescriptionCheck.IsChecked = existingTimer.ChangeDescription;
                    NewDescriptionBox.Text = existingTimer.ChangeDescription
                        ? existingTimer.NewDescription
                        : (account.Description ?? "");
                }
                else
                {
                    var defaultTarget = DateTime.Now.AddDays(1);
                    TargetDateBox.Text = defaultTarget.ToString("dd.MM.yyyy");
                    TargetTimeBox.Text = defaultTarget.ToString("HH:mm");

                    ChangeGroupCheck.IsChecked = true;
                    ChangeDescriptionCheck.IsChecked = false;
                    NewDescriptionBox.Text = account.Description ?? "";
                }

                UpdateActionControlsState();
                UpdateTriggerPreview();
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void LoadGroupOptions(string? selectedGroupId)
        {
            var options = new List<GroupComboOption>
            {
                new()
                {
                    Id = "",
                    Name = "Без группы",
                    ColorBrush = (Brush)FindResource("TextMutedBrush")
                }
            };

            foreach (var g in _groupsService.GetGroups())
            {
                Color c;
                try { c = (Color)ColorConverter.ConvertFromString(g.ColorHex); }
                catch { c = Color.FromRgb(26, 159, 255); }
                var brush = new SolidColorBrush(c);
                brush.Freeze();

                options.Add(new GroupComboOption
                {
                    Id = g.Id,
                    Name = g.Name,
                    ColorBrush = brush
                });
            }

            TargetGroupCombo.ItemsSource = options;
            var match = options.FirstOrDefault(o => string.Equals(o.Id, selectedGroupId ?? "", StringComparison.OrdinalIgnoreCase))
                        ?? options.FirstOrDefault();
            TargetGroupCombo.SelectedItem = match;
        }

        private void UpdateActionControlsState()
        {
            bool grp = ChangeGroupCheck.IsChecked == true;
            TargetGroupCombo.IsEnabled = grp;

            bool desc = ChangeDescriptionCheck.IsChecked == true;
            NewDescriptionBox.IsEnabled = desc;
        }

        private bool TryResolveTriggerUtc(out DateTime triggerUtc, out string error)
        {
            triggerUtc = DateTime.UtcNow;
            error = "";

            if (ModeExactDateRadio.IsChecked == true)
            {
                if (!DateTime.TryParseExact(TargetDateBox.Text?.Trim(), "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var datePart))
                {
                    error = "Укажите дату в формате ДД.ММ.ГГГГ (например, 20.12.2026).";
                    return false;
                }

                if (!TimeSpan.TryParseExact(TargetTimeBox.Text?.Trim(), new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out var timePart))
                {
                    error = "Укажите время в формате ЧЧ:ММ (например, 18:30).";
                    return false;
                }

                var localTarget = datePart.Date.Add(timePart);
                if (localTarget <= DateTime.Now)
                {
                    error = "Выбранная дата и время уже прошли.";
                    return false;
                }

                triggerUtc = localTarget.ToUniversalTime();
                return true;
            }
            else
            {
                if (!int.TryParse(DaysBox.Text?.Trim(), out int days) || days < 0 || days > 3650)
                {
                    error = "Дни должны быть от 0 до 3650.";
                    return false;
                }

                if (!int.TryParse(HoursBox.Text?.Trim(), out int hours) || hours < 0 || hours > 23)
                {
                    error = "Часы должны быть от 0 до 23.";
                    return false;
                }

                if (!int.TryParse(MinutesBox.Text?.Trim(), out int minutes) || minutes < 0 || minutes > 59)
                {
                    error = "Минуты должны быть от 0 до 59.";
                    return false;
                }

                var span = new TimeSpan(days, hours, minutes, 0);
                if (span <= TimeSpan.Zero)
                {
                    error = "Укажите длительность больше 0 минут.";
                    return false;
                }

                triggerUtc = DateTime.UtcNow.Add(span);
                return true;
            }
        }

        private void UpdateTriggerPreview()
        {
            if (TriggerPreviewText == null) return;

            if (!TryResolveTriggerUtc(out var triggerUtc, out var error))
            {
                TriggerPreviewText.Text = $"⚠ {error}";
                TriggerPreviewText.SetResourceReference(TextBlock.ForegroundProperty, "WarningOrangeBrush");
                return;
            }

            var local = triggerUtc.ToLocalTime();
            var rem = triggerUtc - DateTime.UtcNow;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;

            string remText = $"{(int)rem.TotalDays} дн. {rem.Hours} ч. {rem.Minutes} мин.";
            TriggerPreviewText.Text = $"Сработает: {local:dd.MM.yyyy HH:mm} (через {remText})";
            TriggerPreviewText.SetResourceReference(TextBlock.ForegroundProperty, "SteamBlueBrush");
        }

        private void ModeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (DurationPanel == null || ExactDatePanel == null) return;

            bool isDuration = ModeDurationRadio.IsChecked == true;
            DurationPanel.Visibility = isDuration ? Visibility.Visible : Visibility.Collapsed;
            ExactDatePanel.Visibility = isDuration ? Visibility.Collapsed : Visibility.Visible;

            if (!_isInitializing)
                UpdateTriggerPreview();
        }

        private void TimingInput_Changed(object sender, TextChangedEventArgs e)
        {
            if (_isInitializing) return;
            UpdateTriggerPreview();
        }

        private void PresetBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string spec) return;
            var parts = spec.Split(':');
            if (parts.Length != 3) return;

            _isInitializing = true;
            try
            {
                DaysBox.Text = parts[0];
                HoursBox.Text = parts[1];
                MinutesBox.Text = parts[2];
            }
            finally
            {
                _isInitializing = false;
            }

            UpdateTriggerPreview();
        }

        private void ActionCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            UpdateActionControlsState();
        }

        private void ManageGroupsBtn_Click(object sender, RoutedEventArgs e)
        {
            var currentTargetId = (TargetGroupCombo.SelectedItem as GroupComboOption)?.Id;
            var dialog = new GroupsManagerDialog(_groupsService, _knownLogins) { Owner = this };
            dialog.ShowDialog();

            if (dialog.Changed)
            {
                GroupsModified = true;
                LoadGroupOptions(currentTargetId);
            }
        }

        private void DeleteTimerBtn_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Удалить активный таймер для этого аккаунта?", "Таймер",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            TimerRemoved = true;
            ResultTimer = null;
            DialogResult = true;
            Close();
        }

        private void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!TryResolveTriggerUtc(out var triggerUtc, out var error))
            {
                MessageBox.Show(error, "Таймер", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            bool changeGroup = ChangeGroupCheck.IsChecked == true;
            bool changeDesc = ChangeDescriptionCheck.IsChecked == true;

            if (!changeGroup && !changeDesc)
            {
                MessageBox.Show("Выберите хотя бы одно действие по истечении таймера (смена группы или изменение описания).",
                    "Таймер", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var selectedGroupId = (TargetGroupCombo.SelectedItem as GroupComboOption)?.Id ?? "";

            ResultTimer = new AccountTimerConfig
            {
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                TriggerAtUtc = triggerUtc,
                ChangeGroup = changeGroup,
                TargetGroupId = changeGroup ? selectedGroupId : "",
                ChangeDescription = changeDesc,
                NewDescription = changeDesc ? (NewDescriptionBox.Text ?? "").Trim() : ""
            };

            DialogResult = true;
            Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
