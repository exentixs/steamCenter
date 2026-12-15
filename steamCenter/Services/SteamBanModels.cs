using System.Text.Json;
using System.Text.Json.Serialization;

namespace steamCenter.Services
{
    /// <summary>Публичная модель статуса блокировок (используется в UI/MVVM).</summary>
    public sealed record BanStatus
    {
        public string SteamId { get; init; } = "";
        public bool VacBanned { get; init; }
        public int NumberOfGameBans { get; init; }
        public bool CommunityBanned { get; init; }

        // Дополнительные поля из того же ответа API — бесплатны, полезны для UI.
        public int NumberOfVacBans { get; init; }
        public int DaysSinceLastBan { get; init; }
        public string EconomyBan { get; init; } = "none";

        /// <summary>Любая блокировка вообще.</summary>
        public bool IsBanned => VacBanned || NumberOfGameBans > 0 || CommunityBanned;

        /// <summary>Готовая строка для биндинга (без конвертера в XAML).</summary>
        public string Summary => IsBanned switch
        {
            false => "Чист",
            true when VacBanned && NumberOfGameBans > 0 => $"VAC + {NumberOfGameBans} game ban(s)",
            true when VacBanned => "VAC ban",
            true when NumberOfGameBans > 0 => $"{NumberOfGameBans} game ban(s)",
            _ => "Community ban"
        };

        /// <summary>Подробности блокировок для всплывающей подсказки.</summary>
        public string DetailsTooltip => !IsBanned && string.Equals(EconomyBan, "none", StringComparison.OrdinalIgnoreCase)
            ? "VAC, Game и Community блокировки отсутствуют"
            : $"VAC: {(VacBanned ? $"да ({NumberOfVacBans})" : "нет")} | " +
              $"Game bans: {NumberOfGameBans} | " +
              $"Community: {(CommunityBanned ? "да" : "нет")} | " +
              $"Trade/Economy: {EconomyBan}" +
              (DaysSinceLastBan > 0 ? $" | Дней с последнего бана: {DaysSinceLastBan}" : "");
    }

    // ---- DTO для десериализации ответа GetPlayerBans ----

    internal sealed class PlayerBansEnvelope
    {
        [JsonPropertyName("players")]
        public List<PlayerBansDto> Players { get; init; } = new();
    }

    internal sealed class PlayerBansDto
    {
        [JsonPropertyName("SteamId")] public string SteamId { get; init; } = "";
        [JsonPropertyName("CommunityBanned")] public bool CommunityBanned { get; init; }
        [JsonPropertyName("VACBanned")] public bool VacBanned { get; init; }
        [JsonPropertyName("EconomyBan")] public string EconomyBan { get; init; } = "none";

        [JsonPropertyName("NumberOfVACBans")]
        [JsonConverter(typeof(FlexibleInt32Converter))]
        public int NumberOfVacBans { get; init; }

        [JsonPropertyName("NumberOfGameBans")]
        [JsonConverter(typeof(FlexibleInt32Converter))]
        public int NumberOfGameBans { get; init; }

        [JsonPropertyName("DaysSinceLastBan")]
        [JsonConverter(typeof(FlexibleInt32Converter))]
        public int DaysSinceLastBan { get; init; }
    }

    /// <summary>
    /// Steam в разных эндпоинтах/версиях отдаёт числа то как number, то как string,
    /// поэтому читаем оба варианта — иначе один такой ответ обнулит весь батч.
    /// </summary>
    internal sealed class FlexibleInt32Converter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return reader.TryGetInt32(out var number) ? number : (int)reader.GetDouble();
                case JsonTokenType.String:
                    return int.TryParse(reader.GetString(), out var parsed) ? parsed : 0;
                case JsonTokenType.Null:
                    return 0;
                default:
                    throw new JsonException($"Неожиданный токен {reader.TokenType} для int");
            }
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
            => writer.WriteNumberValue(value);
    }
}
