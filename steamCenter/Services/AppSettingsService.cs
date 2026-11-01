using System.IO;
using Newtonsoft.Json;

namespace steamCenter.Services
{
    /// <summary>
    /// Настройки приложения (пока — только Steam Web API Key).
    /// Ключ лежит зашифрованным через <see cref="CryptoService"/> в отдельном файле,
    /// не в accounts.json: там словарь аккаунтов, мешать туда настройки нельзя.
    /// </summary>
    public sealed class AppSettingsService
    {
        private sealed class SettingsData
        {
            public string EncryptedSteamApiKey { get; set; } = "";
        }

        private readonly LoggerService _logger;
        private readonly CryptoService _crypto;
        private readonly object _lock = new();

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
                var encrypted = LoadUnsafe().EncryptedSteamApiKey;
                if (string.IsNullOrEmpty(encrypted))
                    return "";

                try
                {
                    return _crypto.Decrypt(encrypted)?.Trim() ?? "";
                }
                catch (Exception ex)
                {
                    // Повреждённый файл настроек не должен ронять приложение.
                    _logger?.Error("Не удалось расшифровать Steam API Key", ex);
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
                    var file = SettingsFile;
                    var directory = Path.GetDirectoryName(file);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    var data = LoadUnsafe();
                    data.EncryptedSteamApiKey = string.IsNullOrWhiteSpace(apiKey)
                        ? ""
                        : _crypto.Encrypt(apiKey.Trim());

                    // Пишем через временный файл, чтобы не потерять настройки при сбое.
                    var temporaryFile = file + ".tmp";
                    File.WriteAllText(temporaryFile, JsonConvert.SerializeObject(data, Formatting.Indented));
                    File.Move(temporaryFile, file, true);

                    _logger?.Info(string.IsNullOrWhiteSpace(apiKey)
                        ? "Steam API Key удалён"
                        : "Steam API Key сохранён");
                }
                catch (Exception ex)
                {
                    _logger?.Error("Ошибка сохранения настроек приложения", ex);
                }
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
