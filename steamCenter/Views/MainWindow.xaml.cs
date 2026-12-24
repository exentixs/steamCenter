using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Newtonsoft.Json;
using steamCenter.Plugins;
using steamCenter.Services;

namespace steamCenter
{
    public partial class MainWindow : Window
    {
        private LoggerService _logger;
        private CredentialService _credentials;
        private readonly AppSettingsService _appSettings;
        private readonly AccountGroupsService _groupsService;
        private readonly VacLiveCacheService _vacLiveCache;
        private List<SteamAccount> _accounts = new List<SteamAccount>();
        private string _sourceId = "";
        private string _steamPath;
        private SteamAccount? _currentContextAccount;
        private bool _bansCheckRunning;
        private bool _vacLiveCheckRunning;
        private CancellationTokenSource? _vacLiveBatchCts;

        private const string GroupFilterAll = "__ALL__";
        private const string GroupFilterNone = "__NONE__";
        private string _selectedGroupFilter = GroupFilterAll;
        private readonly DispatcherTimer _accountTimersClock;

        private AccountAutoSyncService? _autoSync;
        private bool _autoSyncInProgress;          // защита от наложения синков
        private bool _initialLoadCompleted;        // до первичной загрузки не синкаем
        private DateTime _lastSilentSyncUtc = DateTime.MinValue;
        private static readonly TimeSpan SilentSyncThrottle = TimeSpan.FromSeconds(2);

        // Команды для горячих клавиш из MainWindow.xaml (Ctrl+F, F5, Ctrl+N, Ctrl+,)
        public ICommand FocusSearchCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand NewAccountCommand { get; }
        public ICommand OpenSettingsCommand { get; }

        public MainWindow()
        {
            FocusSearchCommand = new RelayCommand(() =>
            {
                SearchBox?.Focus();
                SearchBox?.SelectAll();
            });
            RefreshCommand = new RelayCommand(RefreshList);
            NewAccountCommand = new RelayCommand(OpenAddAccount);
            OpenSettingsCommand = new RelayCommand(OpenSettings);

            InitializeComponent();
            PreviewMouseLeftButtonDown += Window_PreviewMouseLeftButtonDown;

            _logger = new LoggerService();
            _steamPath = DetectSteamPath();
            _credentials = new CredentialService(_logger);
            _appSettings = new AppSettingsService(_logger);
            _groupsService = new AccountGroupsService(_logger);
            _vacLiveCache = new VacLiveCacheService();

            _accountTimersClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _accountTimersClock.Tick += AccountTimersClock_Tick;

            _autoSync = new AccountAutoSyncService(_steamPath, _logger);
            _autoSync.NewLoginsDetected += OnNewLoginsDetected;

            Loaded += async (s, e) =>
            {
                await LoadAllData();
                await CheckBansAsync(silent: true);
            };
        }

        private void Window_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed)
                return;

            var current = e.OriginalSource as DependencyObject;
            while (current != null)
            {
                if (current is ButtonBase ||
                    current is TextBoxBase ||
                    current is PasswordBox ||
                    current is ComboBox ||
                    current is Slider ||
                    current is ScrollBar ||
                    current is Thumb ||
                    current is MenuItem ||
                    current is ListBoxItem)
                {
                    return;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            try
            {
                DragMove();
            }
            catch
            {
                // Игнорируем, если кнопка мыши уже отпущена
            }
        }

        /// <summary>
        /// Ввод/замена Steam Web API Key.
        /// </summary>
        private async void BtnSteamApiKey_Click(object sender, RoutedEventArgs e)
        {
            var hasKey = !string.IsNullOrEmpty(_appSettings.GetSteamApiKey());

            if (!hasKey)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://steamcommunity.com/dev/apikey")
                    {
                        UseShellExecute = true
                    });
                    _logger.Info("Открыта страница получения Steam API Key");
                }
                catch (Exception ex)
                {
                    _logger.Error("Не удалось открыть страницу получения Steam API Key", ex);
                }
            }

            var dialog = new TextInputDialog(
                hasKey
                    ? "Steam Web API Key уже сохранён. Введите новый ключ для замены, пустое поле — удалить ключ"
                    : "Введите Steam Web API Key — страница получения ключа открыта в браузере (steamcommunity.com/dev/apikey). Ключ хранится зашифрованным")
            {
                Owner = this
            };

            if (dialog.ShowDialog() != true)
                return;

            var key = dialog.InputText?.Trim() ?? "";

            if (key.Length == 0)
            {
                if (!hasKey)
                    return;

                _appSettings.SetSteamApiKey("");
                _logger.Info("Steam Web API Key удалён пользователем");
                MessageBox.Show("Steam Web API Key удалён. Проверка банов больше не выполняется.",
                    "Steam API", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!Regex.IsMatch(key, "^[0-9A-Fa-f]{32}$"))
            {
                MessageBox.Show("Неверный формат ключа: ожидается 32 шестнадцатеричных символа.",
                    "Steam API", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _appSettings.SetSteamApiKey(key);
            _logger.Info("Steam Web API Key обновлён");
            MessageBox.Show("Steam Web API Key сохранён.", "Steam API",
                MessageBoxButton.OK, MessageBoxImage.Information);

            await CheckBansAsync(silent: true);
        }

        private string DetectSteamPath()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (key != null)
                    {
                        var path = key.GetValue("SteamPath")?.ToString()?.Replace('/', '\\');
                        if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                        {
                            _logger?.Info($"Steam найден: {path}");
                            return path;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("Ошибка определения пути Steam", ex);
            }

            var defaultPath = @"C:\Program Files (x86)\Steam";
            _logger?.Info($"Используется путь Steam по умолчанию: {defaultPath}");
            return defaultPath;
        }

        private async Task LoadAllData()
        {
            try
            {
                _credentials.Load();
                _groupsService.Load();
                _vacLiveCache.Load();
                await LoadSteamAccounts();
                ApplyCachedVacLiveToAllAccounts();
                SyncAllAccountsGroupsAndTimers();
                ProcessExpiredTimers();
                _autoSync?.Start(_accounts.Select(a => a.AccountName));
                RebuildGroupFilterChips();
                UpdateAccountsList();
                EnsureTimerClockState();
                _logger.Info("Данные успешно загружены");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка загрузки данных", ex);
                MessageBox.Show($"Ошибка загрузки данных: {ex.Message}", "Ошибка",
                               MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _initialLoadCompleted = true;
            }
        }

        private List<string> LoadFavorites()
        {
            var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamSwitcher");
            var favFile = Path.Combine(appDataDir, "favorites.json");
            if (File.Exists(favFile))
            {
                try
                {
                    var json = File.ReadAllText(favFile);
                    return JsonConvert.DeserializeObject<List<string>>(json) ?? new List<string>();
                }
                catch { }
            }
            return new List<string>();
        }

        private void SaveFavorites(List<string> favorites)
        {
            var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamSwitcher");
            var favFile = Path.Combine(appDataDir, "favorites.json");
            try
            {
                Directory.CreateDirectory(appDataDir);
                File.WriteAllText(favFile + ".tmp", JsonConvert.SerializeObject(favorites));
                File.Move(favFile + ".tmp", favFile, true);
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка сохранения избранного", ex);
            }
        }

        private async Task LoadSteamAccounts()
        {
            var vdfPath = Path.Combine(_steamPath, "config", "loginusers.vdf");

            if (!File.Exists(vdfPath))
            {
                MessageBox.Show($"loginusers.vdf не найден:\n{vdfPath}", "Ошибка",
                               MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                var fileInfo = new FileInfo(vdfPath);
                if (fileInfo.IsReadOnly)
                {
                    fileInfo.IsReadOnly = false;
                }

                string content = File.ReadAllText(vdfPath, Encoding.UTF8);
                _logger.Info($"Файл loginusers.vdf загружен, размер: {content.Length} байт");

                var accountMatches = Regex.Matches(content, @"(""\d{17}"")\s*\{([^}]+)\}", RegexOptions.Singleline);
                _logger.Info($"Найдено блоков аккаунтов: {accountMatches.Count}");

                var favorites = LoadFavorites();
                _accounts.Clear();

                foreach (Match match in accountMatches)
                {
                    try
                    {
                        string steamId = match.Groups[1].Value.Trim('"');
                        string blockContent = match.Groups[2].Value;

                        var nameMatch = Regex.Match(blockContent, @"""AccountName""\s*""([^""]+)""", RegexOptions.IgnoreCase);
                        if (!nameMatch.Success) continue;

                        string accountName = nameMatch.Groups[1].Value;

                        var personaMatch = Regex.Match(blockContent, @"""PersonaName""\s*""([^""]+)""", RegexOptions.IgnoreCase);
                        string personaName = personaMatch.Success ? personaMatch.Groups[1].Value : accountName;

                        DateTime lastLogin = DateTime.MinValue;
                        var timestampMatch = Regex.Match(blockContent, @"""Timestamp""\s*""([^""]+)""", RegexOptions.IgnoreCase);
                        if (timestampMatch.Success && long.TryParse(timestampMatch.Groups[1].Value, out long timestamp) && timestamp > 0)
                        {
                            lastLogin = DateTimeOffset.FromUnixTimeSeconds(timestamp).DateTime;
                        }

                        var hasPassword = _credentials.HasAccount(accountName);
                        var description = _credentials.GetDescription(accountName) ?? "";
                        var skipPasswordPrompt = _credentials.GetSkipPasswordPrompt(accountName);
                        var isFavorite = favorites.Contains(accountName);

                        var avatarPath = await DownloadAvatar(steamId);
                        BitmapImage? avatar = null;
                        if (!string.IsNullOrEmpty(avatarPath) && File.Exists(avatarPath))
                        {
                            try { avatar = new BitmapImage(new Uri(avatarPath)); }
                            catch { }
                        }

                        _accounts.Add(new SteamAccount
                        {
                            AccountName = accountName,
                            AccountId32 = ComputeAccountId32(steamId),
                            SteamId64 = steamId,
                            PersonaName = personaName,
                            Description = description,
                            Avatar = avatar,
                            AvatarPath = avatarPath,
                            IsFavorite = isFavorite,
                            LastLogin = lastLogin,
                            HasPassword = hasPassword,
                            SkipPasswordPrompt = skipPasswordPrompt
                        });

                        _logger.Info($"Добавлен аккаунт: {accountName} ({personaName})");
                    }
                    catch (Exception ex)
                    {
                        _logger.Error($"Ошибка обработки аккаунта", ex);
                    }
                }

                _accounts = _accounts.OrderByDescending(x => x.IsFavorite)
                                     .ThenByDescending(x => x.LastLogin)
                                     .ToList();

                StatusLabel.Text = $"Аккаунтов загружено: {_accounts.Count}";

                if (_accounts.Count == 0)
                {
                    _logger.Warning("Аккаунты не найдены в loginusers.vdf");
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка загрузки Steam аккаунтов", ex);
                MessageBox.Show($"Ошибка загрузки Steam аккаунтов:\n{ex.Message}", "Ошибка",
                               MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task<string> DownloadAvatar(string steamId)
        {
            try
            {
                if (string.IsNullOrEmpty(steamId))
                    return "";

                var avatarDir = Path.Combine(_steamPath, "config", "avatarcache");
                Directory.CreateDirectory(avatarDir);

                var possibleFiles = new[]
                {
                    Path.Combine(avatarDir, $"{steamId}_full.jpg"),
                    Path.Combine(avatarDir, $"{steamId}.jpg"),
                    Path.Combine(avatarDir, $"{steamId}.png")
                };

                foreach (var file in possibleFiles)
                {
                    if (File.Exists(file))
                        return file;
                }

                var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamSwitcher");
                var url = $"https://avatars.steamstatic.com/{steamId}_full.jpg";
                using (var client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(10);
                    var response = await client.GetAsync(url);
                    if (response.IsSuccessStatusCode)
                    {
                        var avatarPath = Path.Combine(appDataDir, "avatars", $"{steamId}.jpg");
                        Directory.CreateDirectory(Path.GetDirectoryName(avatarPath) ?? "");
                        var data = await response.Content.ReadAsByteArrayAsync();
                        await File.WriteAllBytesAsync(avatarPath, data);
                        return avatarPath;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Ошибка загрузки аватара для {steamId}", ex);
            }
            return "";
        }

        private void UpdateAccountsList()
        {
            if (AccountsListBox == null) return;

            IEnumerable<SteamAccount> query = _accounts;

            // Поиск по нику, логину, заметке или группе
            var search = SearchBox?.Text?.Trim();
            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(a =>
                    (a.PersonaName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (a.AccountName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (a.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (a.GroupName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            // Фильтр по группе
            if (_selectedGroupFilter == GroupFilterNone)
                query = query.Where(a => string.IsNullOrEmpty(a.GroupId));
            else if (_selectedGroupFilter != GroupFilterAll)
                query = query.Where(a => string.Equals(a.GroupId, _selectedGroupFilter, StringComparison.OrdinalIgnoreCase));

            // Фильтры
            if (FilterFavRadio?.IsChecked == true)
                query = query.Where(a => a.IsFavorite);
            else if (FilterPwdRadio?.IsChecked == true)
                query = query.Where(a => a.HasPassword);
            else if (FilterBanRadio?.IsChecked == true)
                query = query.Where(a => a.HasBan);

            // Сортировка
            query = (SortCombo?.SelectedIndex ?? 0) switch
            {
                1 => query.OrderByDescending(a => a.LastLogin),
                2 => query.OrderBy(a => a.PersonaName, StringComparer.OrdinalIgnoreCase),
                _ => query.OrderByDescending(a => a.IsFavorite).ThenByDescending(a => a.LastLogin)
            };

            var filtered = query.ToList();
            AccountsListBox.ItemsSource = null;
            AccountsListBox.ItemsSource = filtered;

            if (EmptyStatePanel != null)
                EmptyStatePanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (StatsLabel != null)
                StatsLabel.Text = $"Показано: {filtered.Count} из {_accounts.Count}";

            if (SourcePill != null && SourcePillText != null)
            {
                bool hasSource = !string.IsNullOrEmpty(_sourceId);
                SourcePill.Visibility = hasSource ? Visibility.Visible : Visibility.Collapsed;
                SourcePillText.Text = hasSource ? $"Источник: {_sourceId}" : "Источник: —";
            }
        }

        // ---- Обработчики UI из MainWindow.xaml ----

        private void BtnClearSource_Click(object sender, RoutedEventArgs e)
        {
            _sourceId = "";
            UpdateAccountsList();
            ShowNotification("Источник конфигов сброшен");
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool hasText = !string.IsNullOrEmpty(SearchBox.Text);
            if (SearchPlaceholder != null)
                SearchPlaceholder.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            if (ClearSearchBtn != null)
                ClearSearchBtn.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;

            UpdateAccountsList();
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
                SearchBox.Clear();
        }

        private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();
            SearchBox.Focus();
        }

        private void FilterRadio_Checked(object sender, RoutedEventArgs e) => UpdateAccountsList();

        private void SortCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateAccountsList();

        private void ResetFilters_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Clear();
            FilterAllRadio.IsChecked = true;
            SortCombo.SelectedIndex = 0;
            _selectedGroupFilter = GroupFilterAll;
            RebuildGroupFilterChips();
            UpdateAccountsList();
        }

        private void CardBorder_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is SteamAccount acc)
            {
                _currentContextAccount = acc;
                ShowContextMenu();
                e.Handled = true;
            }
        }

        private void MoreActionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
            {
                _currentContextAccount = acc;
                ShowContextMenu();
            }
        }

        private async void FavoriteButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
            {
                _currentContextAccount = acc;
                await ToggleFavorite();
            }
        }

        private void CopyLoginButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
            {
                Clipboard.SetText(acc.AccountName);
                ShowNotification("Логин скопирован!");
            }
        }

        private void CopyPasswordButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
            {
                var pwd = _credentials.GetPassword(acc.AccountName);
                if (!string.IsNullOrEmpty(pwd))
                {
                    Clipboard.SetText(pwd);
                    ShowNotification("Пароль скопирован!");
                }
                else
                {
                    MessageBox.Show("Пароль не сохранен для этого аккаунта.", "Информация",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
        }

        private void TakeConfigButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
            {
                SetSource(acc);
                UpdateAccountsList();
            }
        }

        private void ApplyConfigButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is SteamAccount acc)
                ApplySource(acc);
        }

        private void ShowContextMenu()
        {
            var contextMenu = new ContextMenu();

            var copyLogin = new MenuItem { Header = "📋 Скопировать Логин", Tag = "copy_login" };
            copyLogin.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(copyLogin);

            var copyPassword = new MenuItem { Header = "📋 Скопировать Пароль", Tag = "copy_password" };
            copyPassword.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(copyPassword);

            var copyEmail = new MenuItem { Header = "📧 Скопировать Email", Tag = "copy_email" };
            copyEmail.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(copyEmail);

            contextMenu.Items.Add(new Separator());

            // Подменю назначения группы
            var groupMenu = new MenuItem { Header = "📁 Назначить группу" };
            var currentGroupId = _currentContextAccount?.GroupId ?? "";

            var noGroupItem = new MenuItem
            {
                Header = string.IsNullOrEmpty(currentGroupId) ? "✓ Без группы" : "Без группы",
                Tag = ""
            };
            noGroupItem.Click += AssignGroupMenuItem_Click;
            groupMenu.Items.Add(noGroupItem);

            var groups = _groupsService.GetGroups();
            if (groups.Count > 0)
            {
                groupMenu.Items.Add(new Separator());
                foreach (var grp in groups)
                {
                    bool isSelected = string.Equals(currentGroupId, grp.Id, StringComparison.OrdinalIgnoreCase);
                    var grpItem = new MenuItem
                    {
                        Header = isSelected ? $"✓ {grp.Name}" : grp.Name,
                        Tag = grp.Id
                    };
                    grpItem.Click += AssignGroupMenuItem_Click;
                    groupMenu.Items.Add(grpItem);
                }
            }

            groupMenu.Items.Add(new Separator());
            var manageGroupsItem = new MenuItem { Header = "⚙ Управлять группами...", Tag = "manage_groups" };
            manageGroupsItem.Click += ContextMenuItem_Click;
            groupMenu.Items.Add(manageGroupsItem);

            contextMenu.Items.Add(groupMenu);

            var timerHeader = _currentContextAccount?.HasTimer == true
                ? "⏱ Изменить / удалить таймер..."
                : "⏱ Привязать таймер...";
            var timerItem = new MenuItem { Header = timerHeader, Tag = "configure_timer" };
            timerItem.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(timerItem);

            var vacLiveItem = new MenuItem { Header = "🛡 Проверить аккаунт (CS2)", Tag = "check_vac_live" };
            vacLiveItem.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(vacLiveItem);

            contextMenu.Items.Add(new Separator());

            var editDesc = new MenuItem { Header = "📝 Изменить описание", Tag = "edit_desc" };
            editDesc.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(editDesc);

            var editAccount = new MenuItem { Header = "✏️ Редактировать данные", Tag = "edit_account" };
            editAccount.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(editAccount);

            contextMenu.Items.Add(new Separator());

            var toggleFav = new MenuItem { Header = "⭐ В избранное / Убрать", Tag = "toggle_fav" };
            toggleFav.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(toggleFav);

            var toggleSkip = new MenuItem { Header = "🔕 Больше не спрашивать пароль", Tag = "toggle_skip" };
            toggleSkip.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(toggleSkip);

            contextMenu.Items.Add(new Separator());

            var delete = new MenuItem { Header = "🗑️ Удалить аккаунт", Tag = "delete" };
            delete.Click += ContextMenuItem_Click;
            contextMenu.Items.Add(delete);

            contextMenu.IsOpen = true;
        }

        private void AssignGroupMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem item || _currentContextAccount == null) return;
            var groupId = item.Tag as string ?? "";

            _groupsService.SetAccountGroup(_currentContextAccount.AccountName, groupId);
            SyncAccountGroupAndTimer(_currentContextAccount, _groupsService.GetGroups().ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase));
            RebuildGroupFilterChips();
            UpdateAccountsList();

            var groupName = string.IsNullOrEmpty(_currentContextAccount.GroupName)
                ? "Без группы"
                : _currentContextAccount.GroupName;
            ShowNotification($"{_currentContextAccount.AccountName} → {groupName}");
        }

        private async void ContextMenuItem_Click(object sender, RoutedEventArgs e)
        {
            var item = sender as MenuItem;
            if (item?.Tag == null || _currentContextAccount == null) return;

            switch (item.Tag.ToString())
            {
                case "copy_login":
                    Clipboard.SetText(_currentContextAccount.AccountName);
                    ShowNotification("Логин скопирован!");
                    break;
                case "copy_password":
                    var pwd = _credentials.GetPassword(_currentContextAccount.AccountName);
                    if (!string.IsNullOrEmpty(pwd))
                    {
                        Clipboard.SetText(pwd);
                        ShowNotification("Пароль скопирован!");
                    }
                    else MessageBox.Show("Пароль не сохранен для этого аккаунта.", "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
                case "copy_email":
                    var email = _credentials.GetEmail(_currentContextAccount.AccountName);
                    if (!string.IsNullOrEmpty(email))
                    {
                        Clipboard.SetText(email);
                        ShowNotification("Email скопирован!");
                    }
                    else MessageBox.Show("Email не сохранен для этого аккаунта.", "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
                case "manage_groups":
                    OpenGroupsManager();
                    break;
                case "configure_timer":
                    OpenTimerDialog(_currentContextAccount);
                    break;
                case "check_vac_live":
                    await CheckSingleAccountVacLiveAsync(_currentContextAccount);
                    break;
                case "edit_desc":
                    await EditDescription();
                    break;
                case "edit_account":
                    await EditAccount();
                    break;
                case "toggle_fav":
                    await ToggleFavorite();
                    break;
                case "toggle_skip":
                    await ToggleSkipPassword();
                    break;
                case "delete":
                    await DeleteAccount();
                    break;
            }
        }

        /// <summary>
        /// Безопасное закрытие Steam через команду -shutdown
        /// </summary>
        private void ShutdownSteamGracefully()
        {
            try
            {
                if (Process.GetProcessesByName("steam").Length > 0)
                {
                    _logger.Info("Отправляем команду -shutdown в Steam");
                    var shutdownProc = Process.Start(Path.Combine(_steamPath, "steam.exe"), "-shutdown");
                    shutdownProc?.WaitForExit(10000);
                    Thread.Sleep(2000);
                    _logger.Info("Steam получил команду на закрытие");
                }

                foreach (var process in Process.GetProcessesByName("steamwebhelper"))
                {
                    try
                    {
                        process.Kill();
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка при закрытии Steam", ex);
            }
        }

        /// <summary>
        /// Безопасное обновление файла loginusers.vdf
        /// </summary>
        private void UpdateLoginUsersVdf(string targetLogin)
        {
            string vdfPath = Path.Combine(_steamPath, "config", "loginusers.vdf");
            if (!File.Exists(vdfPath))
            {
                _logger.Warning("Файл loginusers.vdf не найден.");
                return;
            }

            try
            {
                List<string> lines = File.ReadAllLines(vdfPath, Encoding.UTF8).ToList();
                string targetLower = targetLogin.Trim().ToLower();

                int currentAccountStartIndex = -1;
                int targetAccountStartIndex = -1;

                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i].Trim();

                    if (line.StartsWith("\"7656") && i + 1 < lines.Count && lines[i + 1].Contains("{"))
                    {
                        currentAccountStartIndex = i;
                    }

                    if (line.StartsWith("\"AccountName\"", StringComparison.OrdinalIgnoreCase))
                    {
                        var matches = Regex.Matches(line, @"""([^""]+)""");
                        if (matches.Count >= 2)
                        {
                            string accountInFile = matches[1].Groups[1].Value.Trim().ToLower();
                            if (accountInFile == targetLower)
                            {
                                targetAccountStartIndex = currentAccountStartIndex;
                                _logger.Info($"Найден аккаунт: {accountInFile} на строке {i}");
                            }
                        }
                    }
                }

                if (targetAccountStartIndex == -1)
                {
                    _logger.Warning($"Логин '{targetLogin}' не найден в loginusers.vdf.");
                    return;
                }

                currentAccountStartIndex = -1;
                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i].Trim();

                    if (line.StartsWith("\"7656") && i + 1 < lines.Count && lines[i + 1].Contains("{"))
                    {
                        currentAccountStartIndex = i;
                    }

                    if (line.StartsWith("\"MostRecent\"", StringComparison.OrdinalIgnoreCase))
                    {
                        if (currentAccountStartIndex == targetAccountStartIndex)
                        {
                            lines[i] = lines[i].Replace("\"0\"", "\"1\"");
                            _logger.Info($"Установлен MostRecent=1 для {targetLogin}");
                        }
                        else if (currentAccountStartIndex != -1)
                        {
                            lines[i] = lines[i].Replace("\"1\"", "\"0\"");
                        }
                    }

                    if (line.StartsWith("\"RememberPassword\"", StringComparison.OrdinalIgnoreCase) && currentAccountStartIndex == targetAccountStartIndex)
                    {
                        lines[i] = lines[i].Replace("\"0\"", "\"1\"");
                        _logger.Info($"Установлен RememberPassword=1 для {targetLogin}");
                    }

                    if (line.StartsWith("\"WantsOfflineMode\"", StringComparison.OrdinalIgnoreCase) && currentAccountStartIndex == targetAccountStartIndex)
                    {
                        lines[i] = lines[i].Replace("\"1\"", "\"0\"");
                    }

                    if (line.StartsWith("\"AllowAutoLogin\"", StringComparison.OrdinalIgnoreCase) && currentAccountStartIndex == targetAccountStartIndex)
                    {
                        lines[i] = lines[i].Replace("\"0\"", "\"1\"");
                    }
                }

                File.WriteAllLines(vdfPath, lines, Encoding.UTF8);
                _logger.Info($"Файл loginusers.vdf успешно обновлен для: {targetLogin}");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка при безопасном редактировании файла loginusers.vdf", ex);
            }
        }

        private void SetAutoLoginUser(string accountName)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam", true))
                {
                    if (key != null)
                    {
                        key.SetValue("AutoLoginUser", accountName, RegistryValueKind.String);
                        key.SetValue("RememberPassword", 1, RegistryValueKind.DWord);
                        _logger.Info($"Установлен AutoLoginUser: {accountName}");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка записи в реестр", ex);
            }
        }

        private void StartSteam()
        {
            try
            {
                var steamExe = Path.Combine(_steamPath, "steam.exe");
                if (!File.Exists(steamExe))
                {
                    throw new FileNotFoundException($"steam.exe не найден по пути: {steamExe}");
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = steamExe,
                    UseShellExecute = true
                });
                _logger.Info($"Steam запущен: {steamExe}");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка запуска Steam", ex);
                throw;
            }
        }

        private void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string accountName || string.IsNullOrWhiteSpace(accountName))
                return;

            _logger.Info($"Попытка входа в аккаунт: {accountName}");

            try
            {
                var password = _credentials.GetPassword(accountName);
                if (!string.IsNullOrEmpty(password))
                {
                    try { Clipboard.SetText(password); } catch { }
                }

                StatusLabel.Text = "Закрытие Steam...";
                ShutdownSteamGracefully();

                StatusLabel.Text = "Обновление конфигурации Steam...";
                _autoSync?.SuppressFor(TimeSpan.FromSeconds(3));
                UpdateLoginUsersVdf(accountName);

                StatusLabel.Text = "Настройка автоматического входа...";
                SetAutoLoginUser(accountName);

                StatusLabel.Text = "Запуск Steam...";
                StartSteam();

                var account = _accounts.FirstOrDefault(a => a.AccountName == accountName);
                if (account != null)
                {
                    account.LastLogin = DateTime.Now;
                }

                ShowNotification($"Вход в {accountName} выполнен!");
                UpdateAccountsList();

                StatusLabel.Text = $"Steam запущен с аккаунтом: {accountName}";
                _logger.Info($"Успешный вход в аккаунт: {accountName}");
            }
            catch (Exception ex)
            {
                _logger.Error($"Ошибка входа в аккаунт {accountName}", ex);
                MessageBox.Show($"Ошибка входа: {ex.Message}", "Ошибка",
                               MessageBoxButton.OK, MessageBoxImage.Error);
                StatusLabel.Text = "Ошибка входа";
            }
        }

        private async void OpenAddAccount()
        {
            var reserved = _accounts.Select(a => a.AccountName)
                                    .Concat(_credentials.GetAllLogins())
                                    .Where(l => !string.IsNullOrWhiteSpace(l))
                                    .ToList();

            var dialog = new AddAccountDialog(reserved);
            dialog.Owner = this;
            if (dialog.ShowDialog() == true && dialog.ResultData != null)
            {
                var login = dialog.ResultData.Login.ToLower();

                if (!_credentials.HasAccount(login))
                {
                    _credentials.SetPassword(login, dialog.ResultData.Password);
                    _credentials.SetEmail(login, dialog.ResultData.Email);
                    _credentials.SetEmailPassword(login, dialog.ResultData.EmailPassword);
                    _credentials.SetDescription(login, dialog.ResultData.Description);
                    _credentials.SetAutoCopyConfig(login, dialog.ResultData.AutoCopyConfig);
                    _credentials.Save();
                    await LoadAllData();
                    ShowNotification($"Аккаунт {login} добавлен");
                }
                else
                {
                    MessageBox.Show("Аккаунт уже существует!", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // ---- Автоподхват аккаунтов из loginusers.vdf ----

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            _ = SyncAccountsFromVdfAsync(silent: true);
        }

        protected override void OnClosed(EventArgs e)
        {
            _accountTimersClock.Stop();

            try
            {
                if (_autoSync != null)
                {
                    _autoSync.NewLoginsDetected -= OnNewLoginsDetected;
                    _autoSync.Dispose();
                }
            }
            catch (Exception ex)
            {
                _logger?.Warning($"Остановка автоподхвата: {ex.Message}");
            }

            _autoSync = null;
            base.OnClosed(e);
        }

        private void OnNewLoginsDetected(IReadOnlyList<string> logins)
        {
            _logger.Info($"Автоподхват: обнаружены новые аккаунты ({logins.Count}): {string.Join(", ", logins)}");
            _ = SyncAccountsFromVdfAsync(silent: true);
        }

        private async Task SyncAccountsFromVdfAsync(bool silent)
        {
            if (_autoSync == null || _autoSyncInProgress || !_initialLoadCompleted)
                return;

            if (silent && DateTime.UtcNow - _lastSilentSyncUtc < SilentSyncThrottle)
                return;

            _autoSyncInProgress = true;
            _lastSilentSyncUtc = DateTime.UtcNow;

            try
            {
                var entries = await Task.Run(() => _autoSync.ReadEntries());
                var changed = await ApplyVdfEntriesAsync(entries);

                if (changed)
                {
                    SyncAllAccountsGroupsAndTimers();
                    _accounts = _accounts.OrderByDescending(x => x.IsFavorite)
                                         .ThenByDescending(x => x.LastLogin)
                                         .ToList();
                    RebuildGroupFilterChips();
                    UpdateAccountsList();
                    EnsureTimerClockState();
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка автоподхвата аккаунтов из loginusers.vdf", ex);
                if (!silent)
                    MessageBox.Show($"Не удалось обновить список аккаунтов: {ex.Message}", "Ошибка",
                                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _autoSyncInProgress = false;
            }
        }

        private async Task<bool> ApplyVdfEntriesAsync(IReadOnlyList<LoginUserEntry> entries)
        {
            bool changed = false;

            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.AccountName))
                    continue;

                var existing = _accounts.FirstOrDefault(a =>
                    string.Equals(a.AccountName, entry.AccountName, StringComparison.OrdinalIgnoreCase));

                if (existing == null)
                {
                    var account = new SteamAccount
                    {
                        AccountName = entry.AccountName,
                        SteamId64 = entry.SteamId64,
                        AccountId32 = ComputeAccountId32(entry.SteamId64),
                        PersonaName = entry.PersonaName,
                        Description = _credentials.GetDescription(entry.AccountName) ?? "",
                        LastLogin = entry.LastLogin,
                        HasPassword = !string.IsNullOrEmpty(_credentials.GetPassword(entry.AccountName)),
                        SkipPasswordPrompt = _credentials.GetSkipPasswordPrompt(entry.AccountName)
                    };

                    _accounts.Add(account);
                    changed = true;
                    _logger.Info($"Автоподхват: добавлен аккаунт «{entry.AccountName}» (SteamID64={entry.SteamId64})");

                    await TryFillAvatarAsync(account);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(existing.SteamId64) && !string.IsNullOrWhiteSpace(entry.SteamId64))
                    {
                        existing.SteamId64 = entry.SteamId64;
                        existing.AccountId32 = ComputeAccountId32(entry.SteamId64);
                        changed = true;
                    }

                    if (string.IsNullOrWhiteSpace(existing.AccountId32) && !string.IsNullOrWhiteSpace(existing.SteamId64))
                    {
                        existing.AccountId32 = ComputeAccountId32(existing.SteamId64);
                        changed = true;
                    }

                    if (string.IsNullOrWhiteSpace(existing.PersonaName) && !string.IsNullOrWhiteSpace(entry.PersonaName))
                    {
                        existing.PersonaName = entry.PersonaName;
                        changed = true;
                    }

                    if (entry.LastLogin > existing.LastLogin)
                    {
                        existing.LastLogin = entry.LastLogin;
                        changed = true;
                    }

                    if (existing.Avatar == null && string.IsNullOrWhiteSpace(existing.AvatarPath)
                        && !string.IsNullOrWhiteSpace(existing.SteamId64))
                        await TryFillAvatarAsync(existing);
                }
            }

            return changed;
        }

        private static string ComputeAccountId32(string steamId64)
        {
            const ulong steamId64Base = 76561197960265728UL;
            return ulong.TryParse(steamId64, out var id64) && id64 > steamId64Base
                ? (id64 - steamId64Base).ToString()
                : "";
        }

        private async Task TryFillAvatarAsync(SteamAccount account)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(account.SteamId64))
                    return;

                var path = await DownloadAvatar(account.SteamId64);
                if (string.IsNullOrWhiteSpace(path))
                    return;

                account.AvatarPath = path;

                try { account.Avatar = new BitmapImage(new Uri(path)); }
                catch { }
            }
            catch (Exception ex)
            {
                _logger.Warning($"Автоподхват: аватар для {account.AccountName} не загружен: {ex.Message}");
            }
        }

        private async Task EditAccount()
        {
            if (_currentContextAccount == null) return;

            var acc = _currentContextAccount;
            var dialog = new EditAccountDialog(
                acc.AccountName,
                _credentials.GetPassword(acc.AccountName) ?? "",
                _credentials.GetEmail(acc.AccountName) ?? "",
                _credentials.GetEmailPassword(acc.AccountName) ?? "",
                _credentials.GetDescription(acc.AccountName) ?? "",
                _credentials.GetAutoCopyConfig(acc.AccountName),
                _credentials.GetSkipPasswordPrompt(acc.AccountName));
            dialog.Owner = this;

            if (dialog.ShowDialog() == true && dialog.ResultData != null)
            {
                var data = dialog.ResultData;
                _credentials.SetPassword(data.Login, data.Password);
                _credentials.SetEmail(data.Login, data.Email);
                _credentials.SetEmailPassword(data.Login, data.EmailPassword);
                _credentials.SetDescription(data.Login, data.Description);
                _credentials.SetAutoCopyConfig(data.Login, data.AutoCopyConfig);
                _credentials.SetSkipPasswordPrompt(data.Login, data.SkipPasswordPrompt);
                _credentials.Save();
                await LoadAllData();
                ShowNotification("Данные обновлены");
            }
        }

        private async Task DeleteAccount()
        {
            if (_currentContextAccount == null) return;

            var acc = _currentContextAccount;
            if (MessageBox.Show($"Удалить аккаунт {acc.AccountName}? Это действие нельзя отменить.",
                               "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _credentials.RemoveAccount(acc.AccountName);
                _credentials.Save();
                _groupsService.SetAccountGroup(acc.AccountName, "");
                _groupsService.SetAccountTimer(acc.AccountName, null);
                await LoadAllData();
                ShowNotification($"Аккаунт {acc.AccountName} удален");
            }
        }

        private async Task EditDescription()
        {
            if (_currentContextAccount == null) return;

            var acc = _currentContextAccount;
            var currentDesc = _credentials.GetDescription(acc.AccountName) ?? "";
            var dialog = new TextInputDialog($"Введите описание для {acc.AccountName}", currentDesc);
            dialog.Owner = this;

            if (dialog.ShowDialog() == true)
            {
                _credentials.SetDescription(acc.AccountName, dialog.InputText);
                _credentials.Save();
                await LoadAllData();
                ShowNotification("Описание обновлено");
            }
        }

        private async Task ToggleSkipPassword()
        {
            if (_currentContextAccount == null) return;

            var acc = _currentContextAccount;
            var current = _credentials.GetSkipPasswordPrompt(acc.AccountName);
            _credentials.SetSkipPasswordPrompt(acc.AccountName, !current);
            _credentials.Save();
            await LoadAllData();
            ShowNotification(!current ? "Уведомления о пароле отключены" : "Уведомления о пароле включены");
        }

        private async Task ToggleFavorite()
        {
            if (_currentContextAccount == null) return;

            var acc = _currentContextAccount;
            var favorites = LoadFavorites();

            if (favorites.Contains(acc.AccountName))
            {
                favorites.Remove(acc.AccountName);
                ShowNotification($"Аккаунт {acc.AccountName} удален из избранного");
            }
            else
            {
                favorites.Add(acc.AccountName);
                ShowNotification($"Аккаунт {acc.AccountName} добавлен в избранное");
            }

            SaveFavorites(favorites);
            await LoadAllData();
        }

        private void SetSource(SteamAccount account)
        {
            _sourceId = account.AccountId32;
            StatusLabel.Text = $"Источник: {_sourceId}";
            ShowNotification($"Источник конфигов установлен: {account.AccountName}");
        }

        private void ApplySource(SteamAccount account)
        {
            if (string.IsNullOrEmpty(_sourceId))
            {
                MessageBox.Show("Сначала выберите источник конфигов (кнопка 'Взять конфиг')",
                               "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                CopyConfigurations(_sourceId, account.AccountId32);
                MessageBox.Show($"Настройки успешно скопированы в {account.AccountName}!",
                               "Успех", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка копирования: {ex.Message}", "Ошибка",
                               MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CopyConfigurations(string sourceId, string targetId)
        {
            try
            {
                var src = Path.Combine(_steamPath, "userdata", sourceId);
                var dst = Path.Combine(_steamPath, "userdata", targetId);

                if (!Directory.Exists(src))
                {
                    _logger.Warning($"Исходная папка конфигов не найдена: {src}");
                    return;
                }

                Directory.CreateDirectory(dst);

                var allowedExtensions = new[] { ".vdf", ".cfg", ".txt" };
                var allowedFolders = new[] { "config", "remote" };

                foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                {
                    var ext = Path.GetExtension(file).ToLower();
                    var relativePath = Path.GetRelativePath(src, file);

                    if (allowedExtensions.Contains(ext) && allowedFolders.Any(f => relativePath.StartsWith(f)))
                    {
                        var targetFile = file.Replace(src, dst);
                        var targetDir = Path.GetDirectoryName(targetFile);
                        if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                        File.Copy(file, targetFile, true);
                    }
                }

                _logger.Info($"Скопированы конфиги из {sourceId} в {targetId}");
                ShowNotification($"Конфиги скопированы");
            }
            catch (Exception ex)
            {
                _logger.Error($"Ошибка копирования конфигов из {sourceId} в {targetId}", ex);
                throw;
            }
        }

        private void OpenDatabase()
        {
            try
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamSwitcher");
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка открытия папки с данными", ex);
                MessageBox.Show($"Не удалось открыть папку: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void RefreshList()
        {
            await LoadAllData();
            ShowNotification("Список обновлен!");
        }

        private void ShowNotification(string message)
        {
            var notification = new NotificationWindow(message, this);
            notification.Show();
        }

        private async Task CheckBansAsync(bool silent)
        {
            if (_bansCheckRunning)
                return;

            var apiKey = _appSettings.GetSteamApiKey();
            if (string.IsNullOrEmpty(apiKey))
            {
                _logger.Warning("Проверка банов пропущена: Steam Web API Key не задан");
                if (!silent)
                    MessageBox.Show("Сначала задайте Steam Web API Key — кнопка «🔑 API Key» внизу окна.",
                        "Steam API", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var targets = _accounts.Where(a => !string.IsNullOrWhiteSpace(a.SteamId64)).ToList();
            if (targets.Count == 0)
            {
                _logger.Info("Проверка банов пропущена: нет аккаунтов со SteamID64");
                if (!silent)
                    MessageBox.Show("Нет аккаунтов со SteamID64 для проверки.",
                        "Steam API", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _bansCheckRunning = true;
            BtnCheckBans.IsEnabled = false;
            var originalContent = BtnCheckBans.Content;
            BtnCheckBans.Content = "⏳ Проверка...";
            StatusLabel.Text = "Проверка банов...";

            try
            {
                var checker = new SteamBanChecker(apiKey, _logger);
                var bans = await checker.GetPlayerBansAsync(targets.Select(a => a.SteamId64));

                int banned = 0;
                foreach (var account in targets)
                {
                    account.BanChecked = true;

                    if (bans.TryGetValue(account.SteamId64, out var status))
                    {
                        account.BanKnown = true;
                        account.HasBan = status.IsBanned;
                        account.BanSummary = status.Summary;
                        if (status.IsBanned) banned++;
                    }
                    else
                    {
                        account.BanKnown = false;
                        account.HasBan = false;
                        account.BanSummary = "";
                    }
                }

                _logger.Info($"Проверка банов завершена: забанено {banned} из {targets.Count}");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка проверки банов", ex);
                if (!silent)
                    MessageBox.Show($"Не удалось проверить баны: {ex.Message}", "Steam API",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _bansCheckRunning = false;
                BtnCheckBans.Content = originalContent ?? "🚫 Проверить баны";
                BtnCheckBans.IsEnabled = true;
                StatusLabel.Text = "Готов";
                UpdateAccountsList();
            }
        }

        private async void BtnCheckBans_Click(object sender, RoutedEventArgs e) => await CheckBansAsync(silent: false);

        private async void BtnCheckAllVacLive_Click(object sender, RoutedEventArgs e)
        {
            if (_vacLiveCheckRunning && _vacLiveBatchCts != null)
            {
                _vacLiveBatchCts.Cancel();
                BtnCheckAllVacLive.IsEnabled = false;
                BtnCheckAllVacLive.Content = "⏳ Остановка...";
                return;
            }

            await CheckAllVacLiveAsync();
        }

        private async Task CheckSingleAccountVacLiveAsync(SteamAccount account)
        {
            if (_vacLiveCheckRunning)
                return;

            if (!uint.TryParse(account.AccountId32, out uint targetAccountId) || targetAccountId == 0)
            {
                MessageBox.Show("У этого аккаунта отсутствует AccountId32.", "Проверка VAC Live",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            uint activeAccountId = Cs2VacLiveChecker.GetActiveSteamAccountId32();
            if (activeAccountId != targetAccountId)
            {
                await CheckAccountsVacLiveBatchAsync(new List<SteamAccount> { account });
                return;
            }

            _vacLiveCheckRunning = true;
            BtnCheckAllVacLive.IsEnabled = false;
            StatusLabel.Text = $"Проверка VAC Live ({account.AccountName})...";

            try
            {
                var status = await Cs2VacLiveChecker.CheckViaSubprocessAsync(targetAccountId, _steamPath);
                if (status.Success)
                {
                    ApplyVacLiveResult(account, status);
                    var summary = status.FormatSummary();
                    _logger.Info($"VAC Live проверка (ID32={targetAccountId}): {summary}");
                    ShowNotification($"CS2 ({account.PersonaName}): {summary}");
                }
                else
                {
                    _logger.Warning($"VAC Live проверка не удалась (ID32={targetAccountId}): {status.Error}");
                    MessageBox.Show(
                        $"Не удалось получить статус VAC Live от CS2 Game Coordinator:\n{status.Error}",
                        "Проверка VAC Live",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка проверки VAC Live", ex);
                MessageBox.Show($"Ошибка проверки VAC Live: {ex.Message}", "Проверка VAC Live",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _vacLiveCheckRunning = false;
                BtnCheckAllVacLive.IsEnabled = true;
                StatusLabel.Text = "Готов";
                UpdateAccountsList();
            }
        }

        private async Task CheckAllVacLiveAsync()
        {
            if (_vacLiveCheckRunning)
                return;

            var targets = _accounts
                .Where(a => !string.IsNullOrWhiteSpace(a.AccountName) &&
                            uint.TryParse(a.AccountId32, out uint id32) && id32 > 0)
                .ToList();

            if (targets.Count == 0)
            {
                MessageBox.Show("Нет аккаунтов с AccountName и AccountId32 для проверки.",
                    "Проверка VAC Live", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(
                $"Будет выполнена проверка {targets.Count} аккаунт(ов): VAC Live, блокировки (при наличии API Key), звание и Premier-рейтинг CS2.\n" +
                "Для каждого аккаунта Steam будет перезапущен в фоне (-silent), а после завершения вернётся исходный аккаунт.\n\nПродолжить?",
                "Проверка аккаунтов (CS2 + Баны)",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes)
                return;

            // Если задан Steam Web API Key — предварительно обновляем VAC / Game / Community баны
            if (!string.IsNullOrEmpty(_appSettings.GetSteamApiKey()))
                await CheckBansAsync(silent: true);

            await CheckAccountsVacLiveBatchAsync(targets);
        }

        private async Task CheckAccountsVacLiveBatchAsync(List<SteamAccount> targets)
        {
            _vacLiveCheckRunning = true;
            _vacLiveBatchCts = new CancellationTokenSource();
            var ct = _vacLiveBatchCts.Token;

            var originalAllContent = BtnCheckAllVacLive.Content;
            BtnCheckAllVacLive.Content = "⏹ Стоп проверка";

            uint originalActiveId = Cs2VacLiveChecker.GetActiveSteamAccountId32();
            string? originalAccountName = _accounts
                .FirstOrDefault(a => string.Equals(a.AccountId32, originalActiveId.ToString(), StringComparison.Ordinal))
                ?.AccountName;
            if (string.IsNullOrWhiteSpace(originalAccountName))
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                    originalAccountName = key?.GetValue("AutoLoginUser")?.ToString();
                }
                catch { }
            }

            int checkedCount = 0;
            int foundCount = 0;

            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var account = targets[i];
                    if (!uint.TryParse(account.AccountId32, out uint targetId32) || targetId32 == 0)
                        continue;

                    StatusLabel.Text = $"Проверка [{i + 1}/{targets.Count}]: {account.PersonaName} ({account.AccountName})...";

                    bool switched = await EnsureSteamAccountActiveAsync(account.AccountName, targetId32, ct);
                    if (!switched)
                    {
                        account.VacLiveChecked = true;
                        account.HasVacLive = false;
                        account.VacLiveSummary = "VAC Live: не удалось войти";
                        account.VacLiveTooltip = "Steam не смог автоматически войти в этот аккаунт (возможно, не сохранён пароль)";
                        UpdateAccountsList();
                        continue;
                    }

                    VacLiveStatus status = await Cs2VacLiveChecker.CheckViaSubprocessAsync(targetId32, _steamPath, ct);
                    if (!status.Success && status.Error.Contains("CreateSteamPipe", StringComparison.OrdinalIgnoreCase))
                    {
                        await Task.Delay(2500, ct);
                        status = await Cs2VacLiveChecker.CheckViaSubprocessAsync(targetId32, _steamPath, ct);
                    }

                    if (status.Success)
                    {
                        ApplyVacLiveResult(account, status);
                        checkedCount++;
                        if (status.IsActivePenalty)
                            foundCount++;
                        _logger.Info($"VAC Live [{account.AccountName}]: {status.FormatSummary()}");
                    }
                    else
                    {
                        account.VacLiveChecked = true;
                        account.HasVacLive = false;
                        account.VacLiveSummary = $"VAC Live: {status.Error}";
                        account.VacLiveTooltip = status.Error;
                        _logger.Warning($"VAC Live [{account.AccountName}]: {status.Error}");
                    }

                    UpdateAccountsList();
                }

                ShowNotification($"Проверка завершена: проверено {checkedCount}/{targets.Count}, активных VAC Live/КД: {foundCount}");
            }
            catch (OperationCanceledException)
            {
                _logger.Info("Массовая проверка VAC Live остановлена пользователем");
                ShowNotification($"Проверка VAC Live остановлена (проверено {checkedCount} из {targets.Count})");
            }
            catch (Exception ex)
            {
                _logger.Error("Ошибка массовой проверки VAC Live", ex);
                MessageBox.Show($"Ошибка проверки VAC Live: {ex.Message}", "Проверка VAC Live",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(originalAccountName) && originalActiveId > 0)
                {
                    uint nowActive = Cs2VacLiveChecker.GetActiveSteamAccountId32();
                    if (nowActive != originalActiveId)
                    {
                        StatusLabel.Text = $"Возврат Steam в {originalAccountName}...";
                        try
                        {
                            await EnsureSteamAccountActiveAsync(originalAccountName, originalActiveId, CancellationToken.None);
                        }
                        catch (Exception ex)
                        {
                            _logger.Warning($"Не удалось вернуть исходный аккаунт {originalAccountName}: {ex.Message}");
                        }
                    }
                }

                _vacLiveBatchCts?.Dispose();
                _vacLiveBatchCts = null;
                _vacLiveCheckRunning = false;
                BtnCheckAllVacLive.Content = originalAllContent ?? "🛡 Проверить аккаунты";
                BtnCheckAllVacLive.IsEnabled = true;
                StatusLabel.Text = "Готов";
                UpdateAccountsList();
            }
        }

        private void ApplyCachedVacLiveToAllAccounts()
        {
            foreach (var account in _accounts)
            {
                var entry = _vacLiveCache.GetEntry(account.AccountId32, account.SteamId64);
                if (entry == null)
                    continue;

                account.VacLiveChecked = true;
                account.VacLiveIsVacLive = entry.IsVacLive;
                account.VacLiveReason = entry.PenaltyReason;
                account.VacLiveCheckedAtUtc = entry.CheckedAtUtc;
                account.Cs2PremierRating = entry.PremierRating;
                account.Cs2PremierWins = entry.PremierWins;
                account.Cs2ProfileLevel = entry.ProfileLevel;
                account.Cs2ProfileXp = entry.ProfileXp;

                if (entry.HasPenalty && entry.CooldownUntilUtc.HasValue && entry.CooldownUntilUtc.Value > DateTimeOffset.UtcNow)
                {
                    account.HasVacLive = true;
                    account.VacLiveUntilUtc = entry.CooldownUntilUtc.Value;
                    account.RefreshVacLiveDisplay();
                }
                else
                {
                    account.HasVacLive = false;
                    account.VacLiveUntilUtc = null;
                    account.VacLiveSummary = "CS2: Чист";
                    account.VacLiveTooltip = $"CS2 Game Coordinator: блокировки отсутствуют (проверено {entry.CheckedAtUtc.LocalDateTime:dd.MM.yyyy HH:mm})";
                    if (string.IsNullOrWhiteSpace(account.BanTooltip))
                        account.BanTooltip = account.VacLiveTooltip;
                }
            }
        }

        private void ApplyVacLiveResult(SteamAccount? account, VacLiveStatus status)
        {
            if (account == null) return;

            if (uint.TryParse(account.AccountId32, out uint id32) && id32 > 0)
                _vacLiveCache.SaveEntry(id32, account.SteamId64, status);

            account.VacLiveChecked = true;
            account.HasVacLive = status.IsActivePenalty;
            account.VacLiveIsVacLive = status.IsVacLive;
            account.VacLiveReason = status.PenaltyReason;
            account.VacLiveUntilUtc = status.IsActivePenalty ? status.CooldownUntil : null;
            account.VacLiveCheckedAtUtc = DateTimeOffset.UtcNow;
            account.Cs2PremierRating = status.PremierRating;
            account.Cs2PremierWins = status.PremierWins;
            account.Cs2ProfileLevel = status.ProfileLevel;
            account.Cs2ProfileXp = status.ProfileXp;
            account.VacLiveSummary = status.FormatSummary();
            account.VacLiveTooltip = status.FormatTooltip();
            if (status.IsActivePenalty || string.IsNullOrWhiteSpace(account.BanTooltip))
                account.BanTooltip = status.FormatTooltip();

            EnsureTimerClockState();
        }

        private async Task<bool> EnsureSteamAccountActiveAsync(string accountName, uint targetId32, CancellationToken ct)
        {
            uint current = Cs2VacLiveChecker.GetActiveSteamAccountId32();
            if (current == targetId32 && IsSteamProcessAlive())
                return true;

            var steamExe = Path.Combine(_steamPath, "steam.exe");
            if (!File.Exists(steamExe))
                return false;

            // Завершаем текущий Steam
            if (Process.GetProcessesByName("steam").Length > 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(steamExe, "-shutdown") { UseShellExecute = false, CreateNoWindow = true });
                }
                catch { }

                for (int i = 0; i < 20; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Process.GetProcessesByName("steam").Length == 0)
                        break;
                    await Task.Delay(500, ct);
                }

                foreach (var proc in Process.GetProcessesByName("steam"))
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                }
                await Task.Delay(500, ct);
            }

            SetAutoLoginUser(accountName);
            Process.Start(new ProcessStartInfo(steamExe, "-silent") { UseShellExecute = true });

            // Ждём входа в целевой аккаунт и инициализации IPC
            for (int i = 0; i < 50; i++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(500, ct);

                if (Cs2VacLiveChecker.GetActiveSteamAccountId32() == targetId32 && IsSteamProcessAlive())
                {
                    await Task.Delay(2500, ct);
                    return true;
                }
            }

            return false;
        }

        private static bool IsSteamProcessAlive()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                if (key?.GetValue("pid") is int pid && pid > 0)
                {
                    using var proc = Process.GetProcessById(pid);
                    return !proc.HasExited;
                }
            }
            catch { }
            return false;
        }

        private void BtnNewAccount_Click(object sender, RoutedEventArgs e) => OpenAddAccount();
        private void BtnOpenDatabase_Click(object sender, RoutedEventArgs e) => OpenDatabase();
        private void BtnRefresh_Click(object sender, RoutedEventArgs e) => RefreshList();
        private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettings();
        private void BtnManageGroups_Click(object sender, RoutedEventArgs e) => OpenGroupsManager();

        private void OpenSettings()
        {
            var dialog = new SettingsWindow(_appSettings)
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true)
            {
                ShowNotification("Настройки интерфейса сохранены");
            }
        }

        // ---- Группы аккаунтов и таймеры ----

        private void OpenGroupsManager()
        {
            var dialog = new GroupsManagerDialog(_groupsService, _accounts.Select(a => a.AccountName))
            {
                Owner = this
            };
            dialog.ShowDialog();

            if (dialog.Changed)
            {
                SyncAllAccountsGroupsAndTimers();
                RebuildGroupFilterChips();
                UpdateAccountsList();
                EnsureTimerClockState();
            }
        }

        private void OpenTimerDialog(SteamAccount? account)
        {
            if (account == null) return;

            var existing = _groupsService.GetAccountTimer(account.AccountName);
            var dialog = new AccountTimerDialog(
                account,
                _groupsService,
                _accounts.Select(a => a.AccountName),
                existing)
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true)
            {
                _groupsService.SetAccountTimer(account.AccountName, dialog.ResultTimer);
                SyncAllAccountsGroupsAndTimers();
                RebuildGroupFilterChips();
                UpdateAccountsList();
                EnsureTimerClockState();

                if (dialog.TimerRemoved)
                    ShowNotification($"Таймер для {account.AccountName} удалён");
                else if (dialog.ResultTimer != null)
                    ShowNotification($"Таймер для {account.AccountName} установлен");
            }
            else if (dialog.GroupsModified)
            {
                SyncAllAccountsGroupsAndTimers();
                RebuildGroupFilterChips();
                UpdateAccountsList();
            }
        }

        private void SyncAllAccountsGroupsAndTimers()
        {
            var groupsMap = _groupsService.GetGroups()
                .ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);

            foreach (var account in _accounts)
            {
                SyncAccountGroupAndTimer(account, groupsMap);
            }
        }

        private void SyncAccountGroupAndTimer(SteamAccount account, Dictionary<string, AccountGroup> groupsMap)
        {
            var groupId = _groupsService.GetAccountGroupId(account.AccountName);
            if (!string.IsNullOrEmpty(groupId) && groupsMap.TryGetValue(groupId, out var grp))
            {
                account.GroupId = grp.Id;
                account.GroupName = grp.Name;
                account.GroupColorHex = grp.ColorHex;
            }
            else
            {
                account.GroupId = "";
                account.GroupName = "";
                account.GroupColorHex = "#1A9FFF";
            }

            var timer = _groupsService.GetAccountTimer(account.AccountName);
            account.ActiveTimer = timer;

            if (timer != null && timer.IsActive)
            {
                var actionParts = new List<string>();
                if (timer.ChangeGroup)
                {
                    var targetName = string.IsNullOrEmpty(timer.TargetGroupId)
                        ? "Без группы"
                        : (groupsMap.TryGetValue(timer.TargetGroupId, out var tg) ? tg.Name : "Без группы");
                    actionParts.Add($"→ {targetName}");
                }
                if (timer.ChangeDescription)
                {
                    actionParts.Add("Описание");
                }
                account.TimerActionSummary = string.Join(", ", actionParts);
            }
            else
            {
                account.TimerActionSummary = "";
            }
        }

        private void RebuildGroupFilterChips()
        {
            if (GroupFilterChipsPanel == null) return;

            var groups = _groupsService.GetGroups();
            if (_selectedGroupFilter != GroupFilterAll &&
                _selectedGroupFilter != GroupFilterNone &&
                !groups.Any(g => string.Equals(g.Id, _selectedGroupFilter, StringComparison.OrdinalIgnoreCase)))
            {
                _selectedGroupFilter = GroupFilterAll;
            }

            GroupFilterChipsPanel.Children.Clear();

            var chipStyle = (Style)FindResource("FilterChip");

            var allChip = new RadioButton
            {
                Style = chipStyle,
                GroupName = "AccountGroupFilter",
                Content = $"Все ({_accounts.Count})",
                Tag = GroupFilterAll,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 4),
                IsChecked = _selectedGroupFilter == GroupFilterAll
            };
            allChip.Checked += GroupFilterChip_Checked;
            GroupFilterChipsPanel.Children.Add(allChip);

            int noGroupCount = _accounts.Count(a => string.IsNullOrEmpty(a.GroupId));
            var noneChip = new RadioButton
            {
                Style = chipStyle,
                GroupName = "AccountGroupFilter",
                Content = $"Без группы ({noGroupCount})",
                Tag = GroupFilterNone,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 4),
                IsChecked = _selectedGroupFilter == GroupFilterNone
            };
            noneChip.Checked += GroupFilterChip_Checked;
            GroupFilterChipsPanel.Children.Add(noneChip);

            foreach (var grp in groups)
            {
                int count = _accounts.Count(a => string.Equals(a.GroupId, grp.Id, StringComparison.OrdinalIgnoreCase));

                Color c;
                try { c = (Color)ColorConverter.ConvertFromString(grp.ColorHex); }
                catch { c = Color.FromRgb(26, 159, 255); }
                var dotBrush = new SolidColorBrush(c);
                dotBrush.Freeze();

                var contentPanel = new StackPanel { Orientation = Orientation.Horizontal };
                contentPanel.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = dotBrush,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
                contentPanel.Children.Add(new TextBlock
                {
                    Text = $"{grp.Name} ({count})",
                    VerticalAlignment = VerticalAlignment.Center
                });

                var chip = new RadioButton
                {
                    Style = chipStyle,
                    GroupName = "AccountGroupFilter",
                    Content = contentPanel,
                    Tag = grp.Id,
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(0, 0, 6, 4),
                    IsChecked = string.Equals(_selectedGroupFilter, grp.Id, StringComparison.OrdinalIgnoreCase)
                };
                chip.Checked += GroupFilterChip_Checked;
                GroupFilterChipsPanel.Children.Add(chip);
            }
        }

        private void GroupFilterChip_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton rb && rb.Tag is string tag)
            {
                _selectedGroupFilter = tag;
                UpdateAccountsList();
            }
        }

        private void AccountTimersClock_Tick(object? sender, EventArgs e)
        {
            ProcessExpiredTimers();

            foreach (var account in _accounts)
            {
                if (account.HasTimer)
                    account.RefreshTimerDisplay();
                if (account.VacLiveUntilUtc.HasValue)
                    account.RefreshVacLiveDisplay();
            }

            EnsureTimerClockState();
        }

        private void EnsureTimerClockState()
        {
            bool hasActiveTimers = _groupsService.GetActiveTimers().Count > 0 ||
                                   _accounts.Any(a => a.VacLiveUntilUtc.HasValue);
            if (hasActiveTimers && !_accountTimersClock.IsEnabled)
                _accountTimersClock.Start();
            else if (!hasActiveTimers && _accountTimersClock.IsEnabled)
                _accountTimersClock.Stop();
        }

        private void ProcessExpiredTimers()
        {
            var activeTimers = _groupsService.GetActiveTimers();
            if (activeTimers.Count == 0) return;

            var nowUtc = DateTime.UtcNow;
            var expired = activeTimers.Where(t => t.Timer.TriggerAtUtc <= nowUtc).ToList();
            if (expired.Count == 0) return;

            var groupsMap = _groupsService.GetGroups()
                .ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);

            bool anyCredentialsSaved = false;
            var notifications = new List<string>();

            foreach (var (accountName, timer) in expired)
            {
                var changes = new List<string>();
                var account = _accounts.FirstOrDefault(a =>
                    string.Equals(a.AccountName, accountName, StringComparison.OrdinalIgnoreCase));

                if (timer.ChangeGroup)
                {
                    string targetGroupId = timer.TargetGroupId ?? "";
                    string targetGroupName = "Без группы";
                    if (!string.IsNullOrEmpty(targetGroupId) && groupsMap.TryGetValue(targetGroupId, out var tg))
                        targetGroupName = tg.Name;
                    else
                        targetGroupId = "";

                    _groupsService.SetAccountGroup(accountName, targetGroupId);
                    changes.Add($"группа → «{targetGroupName}»");
                }

                if (timer.ChangeDescription)
                {
                    _credentials.SetDescription(accountName, timer.NewDescription);
                    anyCredentialsSaved = true;
                    if (account != null)
                        account.Description = timer.NewDescription;
                    changes.Add("описание обновлено");
                }

                _groupsService.SetAccountTimer(accountName, null);

                if (account != null)
                    SyncAccountGroupAndTimer(account, groupsMap);

                var summary = string.Join(", ", changes);
                _logger.Info($"Сработал таймер для «{accountName}»: {summary}");
                notifications.Add($"⏱ {accountName}: {summary}");
            }

            if (anyCredentialsSaved)
                _credentials.Save();

            RebuildGroupFilterChips();
            UpdateAccountsList();

            if (notifications.Count == 1)
                ShowNotification(notifications[0]);
            else if (notifications.Count > 1)
                ShowNotification($"Сработало таймеров: {notifications.Count}");
        }

        private sealed class RelayCommand : ICommand
        {
            private readonly Action _execute;
            public RelayCommand(Action execute) => _execute = execute;
            public event EventHandler? CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object? parameter) => true;
            public void Execute(object? parameter) => _execute();
        }
    }
}