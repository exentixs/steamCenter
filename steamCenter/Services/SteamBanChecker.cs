using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace steamCenter.Services
{
    /// <summary>Абстракция для DI и юнит-тестов (принцип D из SOLID).</summary>
    public interface ISteamBanChecker
    {
        Task<Dictionary<string, BanStatus>> GetPlayerBansAsync(
            IEnumerable<string> steamIds,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Массовая проверка VAC / Game / Community блокировок через
    /// ISteamUser/GetPlayerBans. Внутри — батчи по 100 ID (лимит Valve).
    /// </summary>
    public sealed class SteamBanChecker : ISteamBanChecker
    {
        private const string Endpoint = "https://api.steampowered.com/ISteamUser/GetPlayerBans/v1/";
        private const int MaxIdsPerRequest = 100;   // жёсткий лимит Steam Web API

        // SteamID64 всегда 17 цифр. Валидация обязательна: steamids склеивается
        // через запятую, иначе мусорный ID с запятой «подмешает» чужие аккаунты.
        private static readonly Regex SteamId64Pattern = new(@"^\d{17}$", RegexOptions.Compiled);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Один статический HttpClient на процесс — правильный паттерн,
        /// иначе сокеты уходят в TIME_WAIT и порты кончаются.
        /// </summary>
        private static readonly HttpClient SharedHttpClient = CreateSharedClient();

        private readonly string _apiKey;
        private readonly HttpClient _http;
        private readonly LoggerService? _logger;
        private readonly int _maxConcurrentRequests;

        public SteamBanChecker(
            string apiKey,
            LoggerService? logger = null,
            HttpClient? httpClient = null,
            int maxConcurrentRequests = 4)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new ArgumentException("Steam Web API Key не задан.", nameof(apiKey));

            _apiKey = apiKey.Trim();
            _logger = logger;
            _maxConcurrentRequests = Math.Clamp(maxConcurrentRequests, 1, 8);

            // Переданный извне клиент принадлежит вызывающему коду — мы его не освобождаем.
            _http = httpClient ?? SharedHttpClient;
        }

        private static HttpClient CreateSharedClient()
        {
            var handler = new SocketsHttpHandler
            {
                // Периодическая пересборка соединений — страховка от «залипших» DNS.
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = System.Net.DecompressionMethods.GZip
                                       | System.Net.DecompressionMethods.Deflate
            };

            return new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
        }

        /// <inheritdoc />
        public async Task<Dictionary<string, BanStatus>> GetPlayerBansAsync(
            IEnumerable<string> steamIds,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(steamIds);

            // Нормализация: trim, валидация, дедупликация — до разбиения на батчи.
            var normalized = steamIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Where(id => SteamId64Pattern.IsMatch(id))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var result = new Dictionary<string, BanStatus>(StringComparer.Ordinal);
            if (normalized.Count == 0)
                return result;

            _logger?.Info($"Проверка банов: {normalized.Count} ID, " +
                          $"батчей: {(normalized.Count + MaxIdsPerRequest - 1) / MaxIdsPerRequest}");

            using var throttle = new SemaphoreSlim(_maxConcurrentRequests, _maxConcurrentRequests);

            // Каждый батч возвращает свой словарь — потом сливаем без блокировок.
            var tasks = normalized.Chunk(MaxIdsPerRequest).Select(async chunk =>
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return await FetchBatchAsync(chunk, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    throttle.Release();
                }
            });

            var batches = await Task.WhenAll(tasks).ConfigureAwait(false);

            foreach (var batch in batches)
                foreach (var pair in batch)
                    result[pair.Key] = pair.Value;

            return result;
        }

        /// <summary>Запрос одного батча (максимум 100 ID).</summary>
        private async Task<Dictionary<string, BanStatus>> FetchBatchAsync(
            string[] ids,
            CancellationToken cancellationToken)
        {
            var batchResult = new Dictionary<string, BanStatus>(ids.Length, StringComparer.Ordinal);

            try
            {
                var url = $"{Endpoint}?key={Uri.EscapeDataString(_apiKey)}&steamids={string.Join(",", ids)}";

                using var response = await _http
                    .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    // Steam на неверный ключ/лимит отдаёт текст, а не JSON.
                    var errorBody = await response.Content
                        .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                    _logger?.Warning($"GetPlayerBans: {(int)response.StatusCode} {response.StatusCode}, " +
                                     $"ID в батче: {ids.Length}, ответ: {Shorten(errorBody, 200)}");
                    return batchResult;
                }

                var json = await response.Content
                    .ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                var envelope = JsonSerializer.Deserialize<PlayerBansEnvelope>(json, JsonOptions);
                if (envelope?.Players is null)
                {
                    _logger?.Warning("GetPlayerBans: пустой ответ без поля 'players'");
                    return batchResult;
                }

                foreach (var dto in envelope.Players)
                {
                    if (string.IsNullOrEmpty(dto.SteamId))
                        continue;

                    batchResult[dto.SteamId] = new BanStatus
                    {
                        SteamId = dto.SteamId,
                        VacBanned = dto.VacBanned,
                        NumberOfGameBans = dto.NumberOfGameBans,
                        CommunityBanned = dto.CommunityBanned,
                        NumberOfVacBans = dto.NumberOfVacBans,
                        DaysSinceLastBan = dto.DaysSinceLastBan,
                        EconomyBan = dto.EconomyBan
                    };
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw; // отмена — это не ошибка, пробрасываем наверх
            }
            catch (TaskCanceledException)
            {
                // Timeout HttpClient (отмена не запрошена пользователем)
                _logger?.Error($"GetPlayerBans: таймаут запроса, ID в батче: {ids.Length}");
            }
            catch (HttpRequestException ex)
            {
                _logger?.Error($"GetPlayerBans: сетевая ошибка, ID в батче: {ids.Length}", ex);
            }
            catch (JsonException ex)
            {
                _logger?.Error($"GetPlayerBans: не разобрали JSON, ID в батче: {ids.Length}", ex);
            }

            return batchResult;
        }

        private static string Shorten(string text, int max)
            => string.IsNullOrEmpty(text) ? "<empty>"
             : text.Length <= max ? text
             : text[..max] + "...";
    }
}
