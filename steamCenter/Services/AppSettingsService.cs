using System.IO;
using Newtonsoft.Json;

namespace steamCenter.Services
{
    /// <summary>
    /// Настройки приложения: зашифрованный Steam Web API Key и параметры интерфейса/темы.
    /// Настройки лежат в отдельном файле settings.json, а не в accounts.json.
    /// </summary>
    public sealed class AppSettingsService
    {
        private sealed class SettingsData
        {
            public string EncryptedSteamApiKey { get; set; } = "";
            public UiSettings? Ui { get; set; }
        }

        private readonly LoggerService _logger;
        private readonly CryptoService _crypto;
        private readonly object _lock = new();
        private string? _cachedSteamApiKey;
        private UiSettings? _cachedUiSettings;

        public AppSettingsService(LoggerService logger)
        {
            _logger = logger;
            _crypto = new CryptoService();
        }

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SteamSwitcher", "settings.json");

        /// <summary>Расшифрованный Steam Web API Key или пустая строка, если он не задан.</summary>
        public string GetSteamApiKey()
        {
            lock (_lock)
            {
                if (_cachedSteamApiKey != null)
                    return _cachedSteamApiKey;

                var encrypted = LoadUnsafe().EncryptedSteamApiKey;
                if (string.IsNullOrEmpty(encrypted))
                {
                    _cachedSteamApiKey = "";
                    return "";
                }

                try
                {
                    _cachedSteamApiKey = _crypto.Decrypt(encrypted)?.Trim() ?? "";
                    return _cachedSteamApiKey;
                }
                catch (Exception ex)
                {
                    // Повреждённый файл настроек не должен ронять приложение.
                    _logger?.Error("Не удалось расшифровать Steam API Key", ex);
                    _cachedSteamApiKey = "";
                    return "";
                }
            }
        }

        /// <summary>Сохраняет Steam Web API Key (пустая строка — удалить ключ).</summary>
        public void SetSteamApiKey(string apiKey)
        {
            lock (_lock)
            {
                try
                {
                    var normalized = string.IsNullOrWhiteSpace(apiKey) ? "" : apiKey.Trim();
                    var file = SettingsFile;
                    var directory = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    var data = LoadUnsafe();
                    data.EncryptedSteamApiKey = string.IsNullOrEmpty(normalized)
                        ? ""
                        : _crypto.Encrypt(normalized);

                    // Пишем через временный файл, чтобы не потерять настройки при сбое.
                    var temporaryFile = file + ".tmp";
                    File.WriteAllText(temporaryFile, JsonConvert.SerializeObject(data, Formatting.Indented));
                    File.Move(temporaryFile, file, true);
                    _cachedSteamApiKey = normalized;

                    _logger?.Info(string.IsNullOrEmpty(normalized)
                        ? "Steam API Key удалён"
                        : "Steam API Key сохранён");
                }
                catch (Exception ex)
                {
                    _logger?.Error("Ошибка сохранения настроек приложения", ex);
                }
            }
        }

        /// <summary>Возвращает текущие настройки темы и интерфейса.</summary>
        public UiSettings GetUiSettings()
        {
            lock (_lock)
            {
                if (_cachedUiSettings != null)
                    return _cachedUiSettings.Clone();

                var loaded = LoadUnsafe().Ui ?? new UiSettings();
                loaded.Normalize();
                _cachedUiSettings = loaded.Clone();
                return loaded;
            }
        }

        /// <summary>Сохраняет настройки темы и интерфейса в settings.json.</summary>
        public void SetUiSettings(UiSettings settings)
        {
            if (settings == null) return;

            lock (_lock)
            {
                try
                {
                    var normalized = settings.Clone();
                    normalized.Normalize();

                    var file = SettingsFile;
                    var directory = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    var data = LoadUnsafe();
                    data.Ui = normalized;

                    var temporaryFile = file + ".tmp";
                    File.WriteAllText(temporaryFile, JsonConvert.SerializeObject(data, Formatting.Indented));
                    File.Move(temporaryFile, file, true);
                    _cachedUiSettings = normalized.Clone();

                    _logger?.Info($"Настройки интерфейса сохранены (тема={normalized.Theme}, эффект={normalized.GlassEffect}, прозрачность={normalized.EnableTransparency})");
                }
                catch (Exception ex)
                {
                    _logger?.Error("Ошибка сохранения настроек интерфейса", ex);
                }
            }
        }

        /// <summary>Быстрая загрузка настроек интерфейса при старте App до создания окна.</summary>
        public static UiSettings LoadUiSettingsStandalone()
        {
            try
            {
                var file = SettingsFile;
                if (!File.Exists(file))
                    return new UiSettings();

                var json = File.ReadAllText(file);
                var data = JsonConvert.DeserializeObject<SettingsData>(json);
                var ui = data?.Ui ?? new UiSettings();
                ui.Normalize();
                return ui;
            }
            catch
            {
                return new UiSettings();
            }
        }

        /// <summary>Загружает настройки с диска; при любой проблеме возвращает пустые.</summary>
        private SettingsData LoadUnsafe()
        {
            try
            {
                var file = SettingsFile;
                if (!File.Exists(file))
                    return new SettingsData();

                var json = File.ReadAllText(file);
                return JsonConvert.DeserializeObject<SettingsData>(json) ?? new SettingsData();
            }
            catch (Exception ex)
            {
                _logger?.Error("Ошибка загрузки настроек приложения", ex);
                return new SettingsData();
            }
        }
    }
}
