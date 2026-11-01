using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace steamCenter
{
    /// <summary>Одна запись аккаунта из loginusers.vdf.</summary>
    public sealed class LoginUserEntry
    {
        public string AccountName { get; set; } = "";
        public string SteamId64 { get; set; } = "";
        public string PersonaName { get; set; } = "";

        /// <summary>Unix-время последнего входа; 0 — данных нет.</summary>
        public long Timestamp { get; set; }

        public bool MostRecent { get; set; }
        public bool AllowAutoLogin { get; set; }

        public DateTime LastLogin => Timestamp > 0
            ? DateTimeOffset.FromUnixTimeSeconds(Timestamp).LocalDateTime
            : DateTime.MinValue;
    }

    /// <summary>
    /// Разбор loginusers.vdf. Ключ блока — SteamID64 (только цифры), внутри — пары "ключ" "значение".
    /// Формат создаёт только сам Steam, поэтому достаточно точечного разбора блоков,
    /// а не полноценного VDF-парсера — новых зависимостей не тянем.
    /// </summary>
    public static class VdfLoginUsersParser
    {
        private static readonly Regex AccountBlockRegex =
            new("\"(?<id>\\d{10,20})\"\\s*\\{", RegexOptions.Compiled);

        private static readonly Regex PairRegex =
            new("\"(?<key>[^\"]+)\"\\s*\"(?<value>[^\"]*)\"", RegexOptions.Compiled);

        /// <summary>Разбирает содержимое файла в список записей. Мусор/недописанный файл → пустой список.</summary>
        public static IReadOnlyList<LoginUserEntry> Parse(string content)
        {
            var result = new List<LoginUserEntry>();
            if (string.IsNullOrWhiteSpace(content))
                return result;

            foreach (Match block in AccountBlockRegex.Matches(content))
            {
                var openBraceIndex = block.Index + block.Length - 1;   // последний символ совпадения — '{'
                var body = ExtractBracedBody(content, openBraceIndex);

                var entry = new LoginUserEntry { SteamId64 = block.Groups["id"].Value };

                foreach (Match pair in PairRegex.Matches(body))
                {
                    var key = pair.Groups["key"].Value;
                    var value = pair.Groups["value"].Value;

                    switch (key.ToLowerInvariant())
                    {
                        case "accountname":
                            entry.AccountName = value;
                            break;
                        case "personaname":
                            entry.PersonaName = value;
                            break;
                        case "timestamp":
                            if (long.TryParse(value, out var timestamp))
                                entry.Timestamp = timestamp;
                            break;
                        case "mostrecent":
                            entry.MostRecent = value == "1";
                            break;
                        case "allowautologin":
                            entry.AllowAutoLogin = value == "1";
                            break;
                    }
                }

                if (!string.IsNullOrWhiteSpace(entry.AccountName))
                    result.Add(entry);
            }

            return result;
        }

        /// <summary>Только логины — для проверки уникальности генерируемых значений.</summary>
        public static IReadOnlyList<string> ParseLoginNames(string content)
            => Parse(content).Select(e => e.AccountName).ToList();

        /// <summary>Возвращает тело блока по позиции открывающей скобки (без самих скобок).</summary>
        private static string ExtractBracedBody(string content, int openBraceIndex)
        {
            if (openBraceIndex < 0 || openBraceIndex >= content.Length || content[openBraceIndex] != '{')
                return "";

            int depth = 0;
            for (int i = openBraceIndex; i < content.Length; i++)
            {
                if (content[i] == '{')
                {
                    depth++;
                }
                else if (content[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return content.Substring(openBraceIndex + 1, i - openBraceIndex - 1);
                }
            }

            // Файл недописан — отдаём то, что успели прочитать, вызывающая сторона решит сама.
            return content.Substring(openBraceIndex + 1);
        }
    }

    /// <summary>
    /// Следит за <SteamPath>\config\loginusers.vdf и сообщает о появлении новых логинов.
    /// Watcher здесь — только сигнал «перечитай файл», истина всегда в самом файле:
    /// Steam пишет этот файл неатомарно и несколько раз за сессию.
    /// </summary>
    public sealed class AccountAutoSyncService : IDisposable
    {
        private const int DebounceMs = 1500;            // пауза после последнего события watcher'а
        private const int StabilityDelayMs = 1500;      // пауза между повторными чтениями
        private const int MaxStabilityRounds = 3;       // максимум 3 пары чтений
        private const int MaxReadAttempts = 5;          // retry на IOException
        private const int ReadRetryDelayMs = 300;

        private readonly string _configDir;
        private readonly string _vdfPath;
        private readonly LoggerService _logger;
        private readonly object _gate = new();
        private readonly HashSet<string> _knownLogins = new(StringComparer.OrdinalIgnoreCase);

        private FileSystemWatcher? _watcher;
        private Timer? _debounceTimer;
        private DateTime _suppressedUntilUtc = DateTime.MinValue;
        private int _reading;                 // 0 — свободно, 1 — идёт чтение
        private volatile bool _disposed;

        /// <summary>Список новых логинов; поднимается на UI-потоке.</summary>
        public event Action<IReadOnlyList<string>>? NewLoginsDetected;

        public AccountAutoSyncService(string steamPath, LoggerService logger)
        {
            _configDir = Path.Combine(steamPath, "config");
            _vdfPath = Path.Combine(_configDir, "loginusers.vdf");
            _logger = logger;
        }

        public string VdfPath => _vdfPath;

        /// <summary>Запускает наблюдение. Идемпотентен: повторный вызов (например, после «Обновить») ничего не ломает.</summary>
        public void Start(IEnumerable<string>? knownLogins = null)
        {
            if (_disposed) return;

            lock (_gate)
            {
                if (knownLogins != null)
                {
                    foreach (var login in knownLogins)
                        if (!string.IsNullOrWhiteSpace(login))
                            _knownLogins.Add(login.Trim());
                }

                if (_watcher != null) return;

                if (!Directory.Exists(_configDir))
                {
                    // Steam не установлен — автоподхват просто выключен, приложение работает как раньше.
                    _logger.Warning($"Автоподхват отключён: каталог {_configDir} не найден (Steam не установлен?)");
                    return;
                }

                try
                {
                    _debounceTimer = new Timer(_ => OnDebounceElapsed(), null, Timeout.Infinite, Timeout.Infinite);

                    _watcher = new FileSystemWatcher(_configDir, "loginusers.vdf")
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
                                     | NotifyFilters.FileName | NotifyFilters.CreationTime,
                        InternalBufferSize = 32 * 1024   // защита от переполнения буфера при частых записях
                    };

                    _watcher.Changed += OnWatcherEvent;
                    _watcher.Created += OnWatcherEvent;
                    _watcher.Renamed += OnWatcherRenamed;
                    _watcher.Error += OnWatcherError;
                    _watcher.EnableRaisingEvents = true;

                    _logger.Info($"Автоподхват аккаунтов запущен: {_vdfPath}");
                }
                catch (Exception ex)
                {
                    _logger.Error("Автоподхват: не удалось запустить наблюдение за loginusers.vdf", ex);
                }
            }
        }

        /// <summary>Не реагировать на события файла заданное время (собственная запись приложения).</summary>
        public void SuppressFor(TimeSpan duration)
        {
            _suppressedUntilUtc = DateTime.UtcNow + duration;
            _logger.Info($"Автоподхват: подавление событий на {duration.TotalSeconds:0} с (собственная запись loginusers.vdf)");
        }

        /// <summary>Досыпает логины в базовый набор (после ручного добавления аккаунта в приложение).</summary>
        public void AmendKnown(IEnumerable<string> logins)
        {
            lock (_gate)
            {
                foreach (var login in logins)
                    if (!string.IsNullOrWhiteSpace(login))
                        _knownLogins.Add(login.Trim());
            }
        }

        /// <summary>Разовое чтение файла (синхронно; вызывать из пула потоков).</summary>
        public IReadOnlyList<LoginUserEntry> ReadEntries() => ReadEntriesInternal();

        /// <summary>Разовое чтение только логинов.</summary>
        public IReadOnlyList<string> ReadLogins()
            => ReadEntries().Select(e => e.AccountName).ToList();

        public void Stop()
        {
            lock (_gate)
            {
                if (_watcher != null)
                {
                    try
                    {
                        _watcher.EnableRaisingEvents = false;
                        _watcher.Changed -= OnWatcherEvent;
                        _watcher.Created -= OnWatcherEvent;
                        _watcher.Renamed -= OnWatcherRenamed;
                        _watcher.Error -= OnWatcherError;
                        _watcher.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning($"Автоподхват: ошибка остановки watcher — {ex.Message}");
                    }

                    _watcher = null;
                }

                if (_debounceTimer != null)
                {
                    try
                    {
                        _debounceTimer.Change(Timeout.Infinite, Timeout.Infinite);
                        _debounceTimer.Dispose();
                    }
                    catch (Exception ex)
                    {
                        _logger.Warning($"Автоподхват: ошибка остановки таймера — {ex.Message}");
                    }

                    _debounceTimer = null;
                }
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Stop();
            _logger.Info("Автоподхват аккаунтов остановлен");
        }

        // ---------- watcher ----------

        private void OnWatcherEvent(object sender, FileSystemEventArgs e)
        {
            // Необработанное исключение в колбэке FileSystemWatcher убивает процесс — ловим всё.
            try { ScheduleRead(); }
            catch (Exception ex) { _logger.Error("Автоподхват: ошибка в обработчике watcher", ex); }
        }

        private void OnWatcherRenamed(object sender, RenamedEventArgs e)
        {
            try { ScheduleRead(); }
            catch (Exception ex) { _logger.Error("Автоподхват: ошибка в обработчике переименования", ex); }
        }

        private void OnWatcherError(object sender, ErrorEventArgs e)
        {
            try
            {
                _logger.Error("Автоподхват: ошибка FileSystemWatcher (возможна потеря событий)", e.GetException());

                // Пробуем поднять наблюдение заново: одно событие Error не должно выключать фичу навсегда.
                if (_watcher != null)
                    _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                _logger.Error("Автоподхват: не удалось перезапустить watcher", ex);
            }
        }

        private void ScheduleRead() => _debounceTimer?.Change(DebounceMs, Timeout.Infinite);

        private void OnDebounceElapsed()
        {
            try
            {
                if (_disposed) return;
                _ = Task.Run(SafeReadAndRaise);
            }
            catch (Exception ex)
            {
                _logger.Error("Автоподхват: не удалось запустить чтение", ex);
            }
        }

        // ---------- чтение ----------

        private void SafeReadAndRaise()
        {
            if (_disposed) return;

            // Уже идёт чтение — этот проход лишний.
            if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0) return;

            try
            {
                if (DateTime.UtcNow < _suppressedUntilUtc) return;

                var entries = ReadStable();

                IReadOnlyList<string> fresh;
                lock (_gate)
                {
                    fresh = entries
                        .Select(e => e.AccountName)
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Where(n => !_knownLogins.Contains(n))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    foreach (var entry in entries)
                        if (!string.IsNullOrWhiteSpace(entry.AccountName))
                            _knownLogins.Add(entry.AccountName);
                }

                if (fresh.Count == 0) return;

                _logger.Info($"Автоподхват: новые аккаунты в loginusers.vdf: {string.Join(", ", fresh)}");
                RaiseOnUiThread(fresh);
            }
            catch (Exception ex)
            {
                _logger.Error("Автоподхват: ошибка обработки loginusers.vdf", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _reading, 0);
            }
        }

        /// <summary>
        /// Читает файл до «стабилизации»: Steam может дописывать его между чтениями,
        /// поэтому сравниваем два подряд снимка списка логинов.
        /// </summary>
        private IReadOnlyList<LoginUserEntry> ReadStable()
        {
            var first = ReadEntriesInternal();
            Thread.Sleep(StabilityDelayMs);
            var stable = ReadEntriesInternal();

            for (int round = 0; round < MaxStabilityRounds && !SameLogins(first, stable); round++)
            {
                first = stable;
                Thread.Sleep(StabilityDelayMs);
                stable = ReadEntriesInternal();
            }

            // Даже если стабилизировать не удалось — работаем с последним снимком,
            // следующий триггер досинхронизирует остаток.
            return stable;
        }

        private static bool SameLogins(IReadOnlyList<LoginUserEntry> a, IReadOnlyList<LoginUserEntry> b)
        {
            if (a.Count != b.Count) return false;

            var setA = new HashSet<string>(a.Select(e => e.AccountName), StringComparer.OrdinalIgnoreCase);
            var setB = new HashSet<string>(b.Select(e => e.AccountName), StringComparer.OrdinalIgnoreCase);
            return setA.SetEquals(setB);
        }

        private IReadOnlyList<LoginUserEntry> ReadEntriesInternal()
        {
            for (int attempt = 0; attempt < MaxReadAttempts; attempt++)
            {
                try
                {
                    if (!File.Exists(_vdfPath))
                        return Array.Empty<LoginUserEntry>();

                    // Steam держит файл открытым — читаем с общим доступом на запись и удаление.
                    using var stream = new FileStream(_vdfPath, FileMode.Open, FileAccess.Read,
                                                      FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    return VdfLoginUsersParser.Parse(reader.ReadToEnd());
                }
                catch (IOException)
                {
                    Thread.Sleep(ReadRetryDelayMs);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(ReadRetryDelayMs);
                }
            }

            _logger.Warning("Автоподхват: не удалось прочитать loginusers.vdf (файл занят), повтор при следующем триггере");
            return Array.Empty<LoginUserEntry>();
        }

        private void RaiseOnUiThread(IReadOnlyList<string> logins)
        {
            var handler = NewLoginsDetected;
            if (handler == null) return;

            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess())
                handler(logins);
            else
                dispatcher.BeginInvoke(new Action(() => handler(logins)));
        }
    }
}
