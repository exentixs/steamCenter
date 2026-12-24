using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json;
using steamCenter.Plugins;
using steamCenter.Services;

namespace steamCenter
{
    public enum AccountBanState
    {
        NotChecked,
        Clean,
        Banned,
        Unknown
    }

    public class SteamAccount : INotifyPropertyChanged
    {
        private string _accountName = "";
        private string _accountId32 = "";
        private string _steamId64 = "";
        private string _personaName = "";
        private string _description = "";
        private BitmapImage? _avatar;
        private string _avatarPath = "";
        private bool _isFavorite;
        private DateTime _lastLogin;
        private bool _hasPassword;
        private bool _skipPasswordPrompt;
        private bool _banChecked;
        private bool _banKnown;
        private bool _hasBan;
        private string _banSummary = "";
        private string _banTooltip = "";
        private bool _vacLiveChecked;
        private bool _hasVacLive;
        private string _vacLiveSummary = "";
        private string _vacLiveTooltip = "";
        private DateTimeOffset? _vacLiveUntilUtc;
        private bool _vacLiveIsVacLive;
        private int _vacLiveReason;
        private DateTimeOffset? _vacLiveCheckedAtUtc;
        private int _cs2PremierRating;
        private int _cs2PremierWins;
        private int _cs2ProfileLevel;
        private int _cs2ProfileXp = -1;
        private bool _isConfigSource;
        private string _groupId = "";
        private string _groupName = "";
        private string _groupColorHex = "#1A9FFF";
        private AccountTimerConfig? _activeTimer;
        private string _timerActionSummary = "";
        private Brush? _cachedGroupBrush;
        private Brush? _cachedGroupBgBrush;
        private string _cachedGroupBrushHex = "";

        public event PropertyChangedEventHandler? PropertyChanged;

        public string AccountName
        {
            get => _accountName;
            set
            {
                if (SetField(ref _accountName, value))
                    OnPropertyChanged(nameof(Initials));
            }
        }

        public string AccountId32
        {
            get => _accountId32;
            set => SetField(ref _accountId32, value);
        }

        public string SteamId64
        {
            get => _steamId64;
            set => SetField(ref _steamId64, value);
        }

        public string PersonaName
        {
            get => _personaName;
            set
            {
                if (SetField(ref _personaName, value))
                    OnPropertyChanged(nameof(Initials));
            }
        }

        public string Description
        {
            get => _description;
            set
            {
                if (SetField(ref _description, value))
                    OnPropertyChanged(nameof(HasDescription));
            }
        }

        public BitmapImage? Avatar
        {
            get => _avatar;
            set
            {
                if (SetField(ref _avatar, value))
                    OnPropertyChanged(nameof(HasAvatar));
            }
        }

        public string AvatarPath
        {
            get => _avatarPath;
            set => SetField(ref _avatarPath, value);
        }

        public bool IsFavorite
        {
            get => _isFavorite;
            set => SetField(ref _isFavorite, value);
        }

        public DateTime LastLogin
        {
            get => _lastLogin;
            set
            {
                if (SetField(ref _lastLogin, value))
                    OnPropertyChanged(nameof(LastLoginFormatted));
            }
        }

        public bool HasPassword
        {
            get => _hasPassword;
            set => SetField(ref _hasPassword, value);
        }

        public bool SkipPasswordPrompt
        {
            get => _skipPasswordPrompt;
            set => SetField(ref _skipPasswordPrompt, value);
        }

        // Статус блокировок Steam. В базу НЕ пишется ([JsonIgnore]) — заполняется заново
        // проверкой при каждом запуске, чтобы в файле не оседали устаревшие данные.
        [JsonIgnore]
        public bool BanChecked
        {
            get => _banChecked;
            set
            {
                if (SetField(ref _banChecked, value))
                {
                    OnPropertyChanged(nameof(BanState));
                    OnPropertyChanged(nameof(BanDisplayText));
                }
            }
        }

        [JsonIgnore]
        public bool BanKnown
        {
            get => _banKnown;
            set
            {
                if (SetField(ref _banKnown, value))
                {
                    OnPropertyChanged(nameof(BanState));
                    OnPropertyChanged(nameof(BanDisplayText));
                }
            }
        }

        [JsonIgnore]
        public bool HasBan
        {
            get => _hasBan;
            set
            {
                if (SetField(ref _hasBan, value))
                {
                    OnPropertyChanged(nameof(BanState));
                    OnPropertyChanged(nameof(BanDisplayText));
                }
            }
        }

        [JsonIgnore]
        public string BanSummary
        {
            get => _banSummary;
            set
            {
                if (SetField(ref _banSummary, value))
                    OnPropertyChanged(nameof(BanDisplayText));
            }
        }

        [JsonIgnore]
        public string BanTooltip
        {
            get => _banTooltip;
            set => SetField(ref _banTooltip, value);
        }

        [JsonIgnore]
        public bool VacLiveChecked
        {
            get => _vacLiveChecked;
            set
            {
                if (SetField(ref _vacLiveChecked, value))
                {
                    OnPropertyChanged(nameof(BanState));
                    OnPropertyChanged(nameof(BanDisplayText));
                }
            }
        }

        [JsonIgnore]
        public bool HasVacLive
        {
            get => _hasVacLive;
            set
            {
                if (SetField(ref _hasVacLive, value))
                {
                    OnPropertyChanged(nameof(BanState));
                    OnPropertyChanged(nameof(BanDisplayText));
                }
            }
        }

        [JsonIgnore]
        public string VacLiveSummary
        {
            get => _vacLiveSummary;
            set
            {
                if (SetField(ref _vacLiveSummary, value))
                    OnPropertyChanged(nameof(BanDisplayText));
            }
        }

        [JsonIgnore]
        public string VacLiveTooltip
        {
            get => _vacLiveTooltip;
            set => SetField(ref _vacLiveTooltip, value);
        }

        [JsonIgnore]
        public DateTimeOffset? VacLiveUntilUtc
        {
            get => _vacLiveUntilUtc;
            set => SetField(ref _vacLiveUntilUtc, value);
        }

        [JsonIgnore]
        public bool VacLiveIsVacLive
        {
            get => _vacLiveIsVacLive;
            set => SetField(ref _vacLiveIsVacLive, value);
        }

        [JsonIgnore]
        public int VacLiveReason
        {
            get => _vacLiveReason;
            set => SetField(ref _vacLiveReason, value);
        }

        [JsonIgnore]
        public DateTimeOffset? VacLiveCheckedAtUtc
        {
            get => _vacLiveCheckedAtUtc;
            set => SetField(ref _vacLiveCheckedAtUtc, value);
        }

        [JsonIgnore]
        public int Cs2PremierRating
        {
            get => _cs2PremierRating;
            set
            {
                if (SetField(ref _cs2PremierRating, value))
                {
                    OnPropertyChanged(nameof(HasCs2Stats));
                    OnPropertyChanged(nameof(Cs2StatsBadgeText));
                    OnPropertyChanged(nameof(Cs2StatsTooltip));
                    OnPropertyChanged(nameof(Cs2PremierDisplayText));
                }
            }
        }

        [JsonIgnore]
        public int Cs2PremierWins
        {
            get => _cs2PremierWins;
            set
            {
                if (SetField(ref _cs2PremierWins, value))
                {
                    OnPropertyChanged(nameof(Cs2StatsTooltip));
                    OnPropertyChanged(nameof(Cs2PremierDisplayText));
                }
            }
        }

        [JsonIgnore]
        public int Cs2ProfileLevel
        {
            get => _cs2ProfileLevel;
            set
            {
                if (SetField(ref _cs2ProfileLevel, value))
                {
                    OnPropertyChanged(nameof(HasCs2Stats));
                    OnPropertyChanged(nameof(Cs2StatsBadgeText));
                    OnPropertyChanged(nameof(Cs2StatsTooltip));
                    OnPropertyChanged(nameof(Cs2RankTitle));
                    OnPropertyChanged(nameof(HasCs2RankIcon));
                    OnPropertyChanged(nameof(Cs2RankIconUri));
                }
            }
        }

        [JsonIgnore]
        public int Cs2ProfileXp
        {
            get => _cs2ProfileXp;
            set
            {
                if (SetField(ref _cs2ProfileXp, value))
                {
                    OnPropertyChanged(nameof(HasCs2Stats));
                    OnPropertyChanged(nameof(Cs2StatsTooltip));
                    OnPropertyChanged(nameof(Cs2XpCurrentText));
                    OnPropertyChanged(nameof(Cs2XpRemainingText));
                    OnPropertyChanged(nameof(Cs2XpBarValue));
                }
            }
        }

        [JsonIgnore]
        public bool HasCs2Stats => _cs2ProfileLevel > 0 || _cs2PremierRating > 0 || _cs2ProfileXp >= 0;

        [JsonIgnore]
        public string Cs2RankTitle => _cs2ProfileLevel > 0
            ? $"Ранг: {VacLiveCacheService.GetProfileRankName(_cs2ProfileLevel)}, {_cs2ProfileLevel}"
            : "Ранг CS2: не проверен";

        [JsonIgnore]
        public string Cs2XpCurrentText => _cs2ProfileXp >= 0 ? $"{_cs2ProfileXp:N0} / 5 000" : "0 / 5 000";

        [JsonIgnore]
        public string Cs2XpRemainingText => _cs2ProfileXp >= 0 ? $"ещё {Math.Max(0, 5000 - _cs2ProfileXp):N0}" : "";

        [JsonIgnore]
        public int Cs2XpBarValue => Math.Clamp(_cs2ProfileXp, 0, 5000);

        [JsonIgnore]
        public string Cs2PremierDisplayText => _cs2PremierRating > 0
            ? (_cs2PremierWins > 0 ? $"{_cs2PremierRating:N0} ({_cs2PremierWins} побед)" : $"{_cs2PremierRating:N0}")
            : "---";

        [JsonIgnore]
        public bool HasBanDisplayText => !string.IsNullOrWhiteSpace(BanDisplayText);

        [JsonIgnore]
        public bool HasCs2RankIcon => _cs2ProfileLevel is >= 1 and <= 40;

        [JsonIgnore]
        public string? Cs2RankIconUri => HasCs2RankIcon
            ? $"pack://application:,,,/Assets/Ranks/level_{_cs2ProfileLevel}.png"
            : null;

        [JsonIgnore]
        public string Cs2StatsBadgeText
        {
            get
            {
                if (!HasCs2Stats) return "";
                string rankPart = _cs2ProfileLevel > 0 ? $"{_cs2ProfileLevel} ранг" : "---";
                string premierPart = _cs2PremierRating > 0 ? $"⚡ {_cs2PremierRating:N0}" : "⚡ ---";
                return $"{rankPart} · {premierPart}";
            }
        }

        [JsonIgnore]
        public string Cs2StatsTooltip
        {
            get
            {
                if (!HasCs2Stats) return "";
                var lines = new List<string>();
                if (_cs2ProfileLevel > 0)
                    lines.Add($"Ранг: {VacLiveCacheService.GetProfileRankName(_cs2ProfileLevel)}, {_cs2ProfileLevel}");
                if (_cs2ProfileXp >= 0)
                {
                    int left = Math.Max(0, 5000 - _cs2ProfileXp);
                    lines.Add($"Опыт: {_cs2ProfileXp:N0} / 5 000 (ещё {left:N0})");
                }
                if (_cs2PremierRating > 0)
                    lines.Add(_cs2PremierWins > 0
                        ? $"Premier рейтинг: {_cs2PremierRating:N0} (побед: {_cs2PremierWins})"
                        : $"Premier рейтинг: {_cs2PremierRating:N0}");
                else
                    lines.Add("Premier рейтинг: --- (не откалиброван)");
                return string.Join("\n", lines);
            }
        }

        public void RefreshVacLiveDisplay()
        {
            if (!_vacLiveChecked || !_vacLiveUntilUtc.HasValue)
                return;

            if (_vacLiveUntilUtc.Value <= DateTimeOffset.UtcNow)
            {
                HasVacLive = false;
                VacLiveUntilUtc = null;
                VacLiveSummary = "CS2: Чист";
                VacLiveTooltip = "CS2: срок блокировки истёк";
                if (!_hasBan)
                    BanTooltip = VacLiveTooltip;
                return;
            }

            VacLiveSummary = VacLiveCacheService.FormatRemainingSummary(_vacLiveIsVacLive, _vacLiveUntilUtc.Value);
            VacLiveTooltip = VacLiveCacheService.FormatRemainingTooltip(
                _vacLiveIsVacLive, _vacLiveUntilUtc.Value, _vacLiveReason, _vacLiveCheckedAtUtc);
            if (_hasVacLive || string.IsNullOrWhiteSpace(BanTooltip))
                BanTooltip = VacLiveTooltip;
        }

        [JsonIgnore]
        public bool IsConfigSource
        {
            get => _isConfigSource;
            set => SetField(ref _isConfigSource, value);
        }

        [JsonIgnore]
        public string GroupId
        {
            get => _groupId;
            set
            {
                if (SetField(ref _groupId, value))
                    OnPropertyChanged(nameof(HasGroup));
            }
        }

        [JsonIgnore]
        public string GroupName
        {
            get => _groupName;
            set
            {
                if (SetField(ref _groupName, value))
                    OnPropertyChanged(nameof(HasGroup));
            }
        }

        [JsonIgnore]
        public string GroupColorHex
        {
            get => _groupColorHex;
            set
            {
                if (SetField(ref _groupColorHex, string.IsNullOrWhiteSpace(value) ? "#1A9FFF" : value))
                {
                    _cachedGroupBrush = null;
                    _cachedGroupBgBrush = null;
                    OnPropertyChanged(nameof(GroupBrush));
                    OnPropertyChanged(nameof(GroupBgBrush));
                }
            }
        }

        [JsonIgnore]
        public bool HasGroup => !string.IsNullOrWhiteSpace(_groupId) && !string.IsNullOrWhiteSpace(_groupName);

        [JsonIgnore]
        public Brush GroupBrush
        {
            get
            {
                EnsureGroupBrushes();
                return _cachedGroupBrush!;
            }
        }

        [JsonIgnore]
        public Brush GroupBgBrush
        {
            get
            {
                EnsureGroupBrushes();
                return _cachedGroupBgBrush!;
            }
        }

        [JsonIgnore]
        public AccountTimerConfig? ActiveTimer
        {
            get => _activeTimer;
            set
            {
                _activeTimer = value;
                OnPropertyChanged(nameof(ActiveTimer));
                OnPropertyChanged(nameof(HasTimer));
                OnPropertyChanged(nameof(TimerDisplayText));
                OnPropertyChanged(nameof(TimerTooltip));
            }
        }

        [JsonIgnore]
        public string TimerActionSummary
        {
            get => _timerActionSummary;
            set
            {
                if (SetField(ref _timerActionSummary, value ?? ""))
                {
                    OnPropertyChanged(nameof(TimerDisplayText));
                    OnPropertyChanged(nameof(TimerTooltip));
                }
            }
        }

        [JsonIgnore]
        public bool HasTimer => _activeTimer != null && _activeTimer.IsActive;

        [JsonIgnore]
        public string TimerDisplayText
        {
            get
            {
                if (_activeTimer == null || !_activeTimer.IsActive) return "";
                var rem = _activeTimer.TriggerAtUtc - DateTime.UtcNow;
                string timePart;
                if (rem <= TimeSpan.Zero)
                    timePart = "сейчас";
                else if (rem.TotalDays >= 1)
                    timePart = $"{(int)rem.TotalDays}д {rem.Hours}ч";
                else if (rem.TotalHours >= 1)
                    timePart = $"{rem.Hours}ч {rem.Minutes}м";
                else
                    timePart = $"{rem.Minutes}м {rem.Seconds:D2}с";

                return string.IsNullOrWhiteSpace(_timerActionSummary)
                    ? $"⏱ {timePart}"
                    : $"⏱ {timePart} • {_timerActionSummary}";
            }
        }

        [JsonIgnore]
        public string TimerTooltip
        {
            get
            {
                if (_activeTimer == null || !_activeTimer.IsActive) return "";
                var localTrigger = _activeTimer.TriggerAtUtc.ToLocalTime();
                var lines = new List<string> { $"Сработает: {localTrigger:dd.MM.yyyy HH:mm}" };
                if (!string.IsNullOrWhiteSpace(_timerActionSummary))
                    lines.Add($"Действие: {_timerActionSummary}");
                if (_activeTimer.ChangeDescription)
                {
                    var desc = string.IsNullOrWhiteSpace(_activeTimer.NewDescription)
                        ? "(очистить описание)"
                        : _activeTimer.NewDescription;
                    lines.Add($"Новое описание: {desc}");
                }
                return string.Join("\n", lines);
            }
        }

        public void RefreshTimerDisplay()
        {
            if (_activeTimer == null) return;
            OnPropertyChanged(nameof(TimerDisplayText));
            OnPropertyChanged(nameof(TimerTooltip));
        }

        private void EnsureGroupBrushes()
        {
            var hex = string.IsNullOrWhiteSpace(_groupColorHex) ? "#1A9FFF" : _groupColorHex;
            if (_cachedGroupBrush != null && _cachedGroupBgBrush != null &&
                string.Equals(_cachedGroupBrushHex, hex, StringComparison.OrdinalIgnoreCase))
                return;

            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(hex); }
            catch { c = Color.FromRgb(26, 159, 255); }

            var fg = new SolidColorBrush(c);
            fg.Freeze();
            var bg = new SolidColorBrush(Color.FromArgb(46, c.R, c.G, c.B));
            bg.Freeze();

            _cachedGroupBrush = fg;
            _cachedGroupBgBrush = bg;
            _cachedGroupBrushHex = hex;
        }

        [JsonIgnore]
        public bool HasAvatar => _avatar != null;

        [JsonIgnore]
        public bool HasDescription => !string.IsNullOrWhiteSpace(_description);

        [JsonIgnore]
        public AccountBanState BanState
        {
            get
            {
                if (_hasVacLive) return AccountBanState.Banned;
                if (_banChecked)
                {
                    if (!_banKnown) return AccountBanState.Unknown;
                    return _hasBan ? AccountBanState.Banned : AccountBanState.Clean;
                }
                if (_vacLiveChecked) return AccountBanState.Clean;
                return AccountBanState.NotChecked;
            }
        }

        [JsonIgnore]
        public string BanDisplayText
        {
            get
            {
                if (_hasVacLive && !string.IsNullOrWhiteSpace(_vacLiveSummary))
                {
                    return _hasBan && !string.IsNullOrWhiteSpace(_banSummary)
                        ? $"{_banSummary} | {_vacLiveSummary}"
                        : _vacLiveSummary;
                }

                return BanState switch
                {
                    AccountBanState.Banned => string.IsNullOrWhiteSpace(_banSummary) ? "Бан" : _banSummary,
                    AccountBanState.Clean => !string.IsNullOrWhiteSpace(_banSummary)
                        ? _banSummary
                        : (!string.IsNullOrWhiteSpace(_vacLiveSummary) ? _vacLiveSummary : "Чист"),
                    AccountBanState.Unknown => "Баны: нет данных",
                    _ => ""
                };
            }
        }

        [JsonIgnore]
        public string Initials
        {
            get
            {
                var source = !string.IsNullOrWhiteSpace(_personaName) ? _personaName.Trim() : _accountName.Trim();
                if (string.IsNullOrEmpty(source)) return "?";
                return source.Length >= 2
                    ? source[..2].ToUpperInvariant()
                    : source.ToUpperInvariant();
            }
        }

        public string LastLoginFormatted
        {
            get
            {
                if (_lastLogin == DateTime.MinValue) return "Был: Никогда";
                var diff = DateTime.Now - _lastLogin;
                string ago = diff.TotalDays >= 1 ? $"{diff.Days} дн. назад" :
                            diff.TotalHours >= 1 ? $"{diff.Hours} ч. назад" :
                            diff.TotalMinutes >= 1 ? $"{diff.Minutes} мин. назад" : "Только что";
                return $"Был: {_lastLogin:dd.MM.yyyy HH:mm} ({ago})";
            }
        }

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
                return false;

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public class SecureAccountData
    {
        public string EncryptedPassword { get; set; } = "";
        public string EncryptedEmail { get; set; } = "";
        public string EncryptedEmailPassword { get; set; } = "";
        public string Description { get; set; } = "";
        public string CreationDate { get; set; } = "";
        public bool AutoCopyConfig { get; set; } = false;
        public bool SkipPasswordPrompt { get; set; } = false;
    }

    /// <summary>
    /// Неблокирующий логгер с фоновой буферизованной записью в файл.
    /// UI-поток никогда не ждёт дискового ввода-вывода.
    /// </summary>
    public class LoggerService : IDisposable
    {
        private readonly string _logPath;
        private readonly BlockingCollection<string> _queue = new(boundedCapacity: 2048);
        private readonly Thread _writerThread;
        private volatile bool _disposed;

        public LoggerService()
        {
            var appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamSwitcher");
            var logDir = Path.Combine(appDataDir, "logs");
            Directory.CreateDirectory(logDir);
            _logPath = Path.Combine(logDir, $"app_{DateTime.Now:yyyyMMdd}.log");

            _writerThread = new Thread(ProcessQueue)
            {
                IsBackground = true,
                Name = "SteamCenterLogger"
            };
            _writerThread.Start();
        }

        public void Info(string message) => WriteLog("INFO", message);
        public void Warning(string message) => WriteLog("WARN", message);
        public void Error(string message, Exception? ex = null)
        {
            WriteLog("ERROR", message);
            if (ex != null) WriteLog("EXCEPTION", ex.ToString());
        }

        private void WriteLog(string level, string message)
        {
            if (_disposed) return;
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} - {level}: {message}";
            try
            {
                _queue.TryAdd(line);
            }
            catch
            {
                // Игнорируем гонку с Dispose при завершении приложения.
            }
        }

        private void ProcessQueue()
        {
            var batch = new StringBuilder(1024);

            try
            {
                foreach (var first in _queue.GetConsumingEnumerable())
                {
                    batch.Clear();
                    batch.AppendLine(first);

                    // Собираем всё накопленное в один системный вызов записи.
                    while (batch.Length < 16384 && _queue.TryTake(out var next))
                    {
                        batch.AppendLine(next);
                    }

                    try
                    {
                        File.AppendAllText(_logPath, batch.ToString());
                    }
                    catch
                    {
                        // Логирование не должно ронять приложение.
                    }
                }
            }
            catch
            {
                // Игнорируем при завершении процесса.
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _queue.CompleteAdding();
                _writerThread.Join(millisecondsTimeout: 1000);
                _queue.Dispose();
            }
            catch
            {
            }
        }
    }

    public class CryptoService
    {
        // Ключ детерминирован солью и секретом — вычисляется один раз на процесс,
        // чтобы не гонять 100 000 итераций PBKDF2 при каждом создании сервиса.
        private static readonly byte[] SharedKey = DeriveKey();

        private static byte[] DeriveKey()
        {
            var salt = Encoding.UTF8.GetBytes("SteamSwitcherSalt2026");
            using var deriveBytes = new Rfc2898DeriveBytes(
                "SteamSwitcherSecureKey2026",
                salt,
                100000,
                HashAlgorithmName.SHA256);
            return deriveBytes.GetBytes(32);
        }

        public string Encrypt(string data)
        {
            if (string.IsNullOrEmpty(data)) return "";

            using var aes = Aes.Create();
            aes.Key = SharedKey;
            aes.GenerateIV();

            using var encryptor = aes.CreateEncryptor();
            using var ms = new MemoryStream();
            ms.Write(aes.IV, 0, aes.IV.Length);
            using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
            using (var sw = new StreamWriter(cs))
            {
                sw.Write(data);
            }
            return Convert.ToBase64String(ms.ToArray());
        }

        public string Decrypt(string encrypted)
        {
            if (string.IsNullOrEmpty(encrypted)) return "";

            var fullCipher = Convert.FromBase64String(encrypted);
            using var aes = Aes.Create();
            var ivLength = aes.BlockSize / 8;
            if (fullCipher.Length <= ivLength) return "";

            var iv = new byte[ivLength];
            var cipher = new byte[fullCipher.Length - ivLength];

            Buffer.BlockCopy(fullCipher, 0, iv, 0, ivLength);
            Buffer.BlockCopy(fullCipher, ivLength, cipher, 0, cipher.Length);

            aes.Key = SharedKey;
            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor();
            using var ms = new MemoryStream(cipher);
            using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
            using var sr = new StreamReader(cs);
            return sr.ReadToEnd();
        }
    }

    public class CredentialService
    {
        private readonly LoggerService _logger;
        private readonly CryptoService _crypto;
        private readonly Dictionary<string, SecureAccountData> _accounts = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();

        public CredentialService(LoggerService logger)
        {
            _logger = logger;
            _crypto = new CryptoService();
        }

        private static string GetAccountsFile()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SteamSwitcher",
                "accounts.json");
        }

        public void Load()
        {
            lock (_lock)
            {
                _accounts.Clear();
                var file = GetAccountsFile();
                if (!File.Exists(file)) return;

                try
                {
                    var json = File.ReadAllText(file);
                    var data = JsonConvert.DeserializeObject<Dictionary<string, SecureAccountData>>(json);
                    if (data != null)
                    {
                        foreach (var kvp in data)
                        {
                            if (!string.IsNullOrWhiteSpace(kvp.Key))
                                _accounts[kvp.Key.Trim().ToLowerInvariant()] = kvp.Value;
                        }
                    }
                    _logger.Info($"Загружено {_accounts.Count} аккаунтов");
                }
                catch (Exception ex)
                {
                    _logger.Error("Ошибка загрузки базы данных", ex);
                }
            }
        }

        public void Save()
        {
            lock (_lock)
            {
                try
                {
                    var file = GetAccountsFile();
                    var tempFile = file + ".tmp";
                    var dir = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    var json = JsonConvert.SerializeObject(_accounts, Formatting.Indented);
                    File.WriteAllText(tempFile, json);
                    File.Move(tempFile, file, true);
                    _logger.Info($"Сохранено {_accounts.Count} аккаунтов");
                }
                catch (Exception ex)
                {
                    _logger.Error("Ошибка сохранения базы данных", ex);
                    throw;
                }
            }
        }

        public string? GetPassword(string login) => GetDecryptedField(login, d => d.EncryptedPassword);
        public void SetPassword(string login, string password) => SetEncryptedField(login, password, (d, v) => d.EncryptedPassword = v);

        public string? GetEmail(string login) => GetDecryptedField(login, d => d.EncryptedEmail);
        public void SetEmail(string login, string email) => SetEncryptedField(login, email, (d, v) => d.EncryptedEmail = v);

        public string? GetEmailPassword(string login) => GetDecryptedField(login, d => d.EncryptedEmailPassword);
        public void SetEmailPassword(string login, string emailPassword) => SetEncryptedField(login, emailPassword, (d, v) => d.EncryptedEmailPassword = v);

        public string? GetDescription(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return null;
            lock (_lock)
            {
                return _accounts.TryGetValue(login.Trim(), out var data) ? data.Description : null;
            }
        }

        public void SetDescription(string login, string description)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            lock (_lock)
            {
                GetOrCreate(login).Description = description ?? "";
            }
        }

        public bool GetSkipPasswordPrompt(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return false;
            lock (_lock)
            {
                return _accounts.TryGetValue(login.Trim(), out var data) && data.SkipPasswordPrompt;
            }
        }

        public void SetSkipPasswordPrompt(string login, bool skip)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            lock (_lock)
            {
                GetOrCreate(login).SkipPasswordPrompt = skip;
            }
        }

        public bool GetAutoCopyConfig(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return false;
            lock (_lock)
            {
                return _accounts.TryGetValue(login.Trim(), out var data) && data.AutoCopyConfig;
            }
        }

        public void SetAutoCopyConfig(string login, bool autoCopy)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            lock (_lock)
            {
                GetOrCreate(login).AutoCopyConfig = autoCopy;
            }
        }

        public bool HasPassword(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return false;
            lock (_lock)
            {
                return _accounts.TryGetValue(login.Trim(), out var data) && !string.IsNullOrEmpty(data.EncryptedPassword);
            }
        }

        public bool HasAccount(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return false;
            lock (_lock)
            {
                return _accounts.ContainsKey(login.Trim());
            }
        }

        public void RemoveAccount(string login)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            lock (_lock)
            {
                _accounts.Remove(login.Trim());
            }
        }

        public List<string> GetAllLogins()
        {
            lock (_lock)
            {
                return _accounts.Keys.ToList();
            }
        }

        private string? GetDecryptedField(string login, Func<SecureAccountData, string> selector)
        {
            if (string.IsNullOrWhiteSpace(login)) return null;
            lock (_lock)
            {
                if (_accounts.TryGetValue(login.Trim(), out var data))
                {
                    var encrypted = selector(data);
                    if (!string.IsNullOrEmpty(encrypted))
                    {
                        try { return _crypto.Decrypt(encrypted); }
                        catch { return null; }
                    }
                }
                return null;
            }
        }

        private void SetEncryptedField(string login, string plainValue, Action<SecureAccountData, string> assign)
        {
            if (string.IsNullOrWhiteSpace(login)) return;
            var encrypted = _crypto.Encrypt(plainValue ?? "");
            lock (_lock)
            {
                assign(GetOrCreate(login), encrypted);
            }
        }

        private SecureAccountData GetOrCreate(string login)
        {
            var normalized = login.Trim().ToLowerInvariant();
            if (!_accounts.TryGetValue(normalized, out var data))
            {
                data = new SecureAccountData();
                _accounts[normalized] = data;
            }
            return data;
        }
    }
}
