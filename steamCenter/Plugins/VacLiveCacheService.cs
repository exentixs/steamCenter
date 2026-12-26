using System.IO;
using Newtonsoft.Json;

namespace steamCenter.Plugins
{
    public sealed class VacLiveCacheEntry
    {
        public uint AccountId32 { get; set; }
        public string SteamId64 { get; set; } = "";
        public bool HasPenalty { get; set; }
        public bool IsVacLive { get; set; }
        public int PenaltyReason { get; set; }
        public DateTimeOffset? CooldownUntilUtc { get; set; }
        public DateTimeOffset CheckedAtUtc { get; set; }
        public int PremierRating { get; set; }
        public int PremierWins { get; set; }
        public int ProfileLevel { get; set; }
        public int ProfileXp { get; set; } = -1;
    }

    /// <summary>
    /// Сохраняет и загружает кэш проверок VAC Live / КД CS2 в %LocalAppData%\SteamSwitcher\vaclive_bans.json.
    /// </summary>
    public sealed class VacLiveCacheService
    {
        private readonly object _lock = new();
        private Dictionary<string, VacLiveCacheEntry> _entries = new(StringComparer.Ordinal);

        public static string CacheFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SteamSwitcher",
            "vaclive_bans.json");

        public void Load()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(CacheFilePath))
                    {
                        _entries = new Dictionary<string, VacLiveCacheEntry>(StringComparer.Ordinal);
                        return;
                    }

                    var json = File.ReadAllText(CacheFilePath);
                    var loaded = JsonConvert.DeserializeObject<Dictionary<string, VacLiveCacheEntry>>(json);
                    _entries = loaded != null
                        ? new Dictionary<string, VacLiveCacheEntry>(loaded, StringComparer.Ordinal)
                        : new Dictionary<string, VacLiveCacheEntry>(StringComparer.Ordinal);

                    // Сбрасываем ошибочно сохранённые нереалистичные рейтинги (> 100 000) из старой версии парсера
                    foreach (var entry in _entries.Values)
                    {
                        if (entry.PremierRating > 100_000)
                        {
                            entry.PremierRating = 0;
                            entry.PremierWins = 0;
                        }
                    }
                }
                catch
                {
                    _entries = new Dictionary<string, VacLiveCacheEntry>(StringComparer.Ordinal);
                }
            }
        }

        public void SaveEntry(uint accountId32, string steamId64, VacLiveStatus status)
        {
            if (accountId32 == 0 || !status.Success)
                return;

            lock (_lock)
            {
                var key = accountId32.ToString();
                _entries[key] = new VacLiveCacheEntry
                {
                    AccountId32 = accountId32,
                    SteamId64 = steamId64 ?? "",
                    HasPenalty = status.IsActivePenalty,
                    IsVacLive = status.IsVacLive,
                    PenaltyReason = status.PenaltyReason,
                    CooldownUntilUtc = status.IsActivePenalty ? status.CooldownUntil : null,
                    CheckedAtUtc = DateTimeOffset.UtcNow,
                    PremierRating = status.PremierRating,
                    PremierWins = status.PremierWins,
                    ProfileLevel = status.ProfileLevel,
                    ProfileXp = status.ProfileXp
                };
                SaveUnsafe();
            }
        }

        public VacLiveCacheEntry? GetEntry(string? accountId32, string? steamId64 = null)
        {
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(accountId32) && _entries.TryGetValue(accountId32.Trim(), out var byId32))
                    return byId32;

                if (!string.IsNullOrWhiteSpace(steamId64))
                {
                    foreach (var entry in _entries.Values)
                    {
                        if (string.Equals(entry.SteamId64, steamId64.Trim(), StringComparison.Ordinal))
                            return entry;
                    }
                }

                return null;
            }
        }

        private void SaveUnsafe()
        {
            try
            {
                var dir = Path.GetDirectoryName(CacheFilePath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var tmp = CacheFilePath + ".tmp";
                File.WriteAllText(tmp, JsonConvert.SerializeObject(_entries, Formatting.Indented));
                File.Move(tmp, CacheFilePath, true);
            }
            catch
            {
                // Не роняем приложение при ошибке записи кэша
            }
        }

        public static string FormatRemainingSummary(bool isVacLive, DateTimeOffset untilUtc)
        {
            var remaining = untilUtc - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return "CS2: Чист";

            string prefix = isVacLive ? "VAC Live" : "КД CS2";
            var localUntil = untilUtc.LocalDateTime;

            if (remaining.TotalDays >= 1)
            {
                int days = (int)remaining.TotalDays;
                return $"{prefix}: осталось {days}д {remaining.Hours}ч (до {localUntil:dd.MM.yyyy})";
            }

            if (remaining.TotalHours >= 1)
            {
                int hours = (int)remaining.TotalHours;
                return $"{prefix}: осталось {hours}ч {remaining.Minutes}м";
            }

            int mins = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
            return $"{prefix}: осталось {mins}м";
        }

        public static string FormatRemainingTooltip(bool isVacLive, DateTimeOffset untilUtc, int reason, DateTimeOffset? checkedAtUtc = null)
        {
            var remaining = untilUtc - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return "CS2: срок блокировки истёк";

            var localUntil = untilUtc.LocalDateTime;
            string prefix = isVacLive ? "VAC Live" : "Кулдаун CS2";
            string checkedPart = checkedAtUtc.HasValue
                ? $" | проверено: {checkedAtUtc.Value.LocalDateTime:dd.MM.yyyy HH:mm}"
                : "";

            return $"{prefix} до {localUntil:dd.MM.yyyy HH:mm} " +
                   $"(осталось {(int)remaining.TotalDays} дн. {remaining.Hours} ч. {remaining.Minutes} мин., reason={reason}{checkedPart})";
        }

        public static string GetProfileRankName(int level) => level switch
        {
            <= 0 => "Нет ранга",
            1 => "Новобранец",
            <= 4 => "Рядовой",
            <= 8 => "Капрал",
            <= 12 => "Сержант",
            <= 16 => "Мастер-сержант",
            <= 20 => "Старший сержант",
            <= 24 => "Лейтенант",
            <= 28 => "Капитан",
            <= 32 => "Майор",
            <= 36 => "Полковник",
            <= 39 => "Бригадный генерал",
            _ => "Маршал"
        };
    }
}
