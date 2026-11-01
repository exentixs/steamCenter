using System.Security.Cryptography;

namespace steamCenter
{
    /// <summary>
    /// Генератор уникальных логина и пароля для новых аккаунтов Steam.
    /// Состояния нет — только статические чистые методы.
    /// </summary>
    public static class CredentialGenerator
    {
        // Алфавит логина: только строчные латинские буквы и цифры.
        // 'l' и 'o' исключены — визуально неотличимы от '1' и '0'.
        // Заглавных нет намеренно: Steam приводит логин к нижнему регистру,
        // и пользователь не должен путаться в UI.
        private const string LoginFirstAlphabet = "abcdefghijkmnopqrstuvwxyz";
        private const string LoginRestAlphabet = "abcdefghijkmnopqrstuvwxyz0123456789";

        // Алфавит пароля: строчные + заглавные + цифры + безопасные спецсимволы.
        // Кавычки, обратный слэш, пробел и перевод строки исключены:
        // они ломают хранение/передачу и не принимаются Steam.
        private const string Lower = "abcdefghijklmnopqrstuvwxyz";
        private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        private const string Digits = "0123456789";
        private const string Symbols = "!@#$%^&*_-+=";
        private const string PasswordAlphabet = Lower + Upper + Digits + Symbols;

        private const int DefaultLoginLength = 10;
        private const int DefaultPasswordLength = 16;
        private const int AttemptsPerLength = 50;   // попыток на одну длину логина
        private const int MaxLengthGrowth = 8;      // на сколько раз можно удлинить логин

        /// <summary>
        /// Логин: первый символ — буква, остальные — буквы/цифры.
        /// Уникальность проверяется по reserved; при исчерпании попыток логин удлиняется,
        /// а не бросается исключение (поведение fail-open).
        /// </summary>
        public static string GenerateLogin(int length = DefaultLoginLength, IEnumerable<string>? reserved = null)
        {
            var taken = new HashSet<string>(
                (reserved ?? Enumerable.Empty<string>()).Where(l => !string.IsNullOrWhiteSpace(l)),
                StringComparer.OrdinalIgnoreCase);

            var currentLength = Math.Max(4, length);

            for (int round = 0; round < MaxLengthGrowth; round++)
            {
                for (int attempt = 0; attempt < AttemptsPerLength; attempt++)
                {
                    var candidate = BuildLogin(currentLength);
                    if (!taken.Contains(candidate))
                        return candidate;
                }

                // Пространство вариантов исчерпано — удлиняем вместо исключения.
                currentLength++;
            }

            // Последний шанс: заметно длиннее, конфликт практически невозможен.
            return BuildLogin(currentLength + 3);
        }

        /// <summary>
        /// Пароль с гарантированным составом: минимум одна строчная, одна заглавная,
        /// одна цифра и один спецсимвол.
        /// </summary>
        public static string GeneratePassword(int length = DefaultPasswordLength)
        {
            var totalLength = Math.Max(4, length);
            var buffer = new char[totalLength];

            buffer[0] = Pick(Lower);
            buffer[1] = Pick(Upper);
            buffer[2] = Pick(Digits);
            buffer[3] = Pick(Symbols);

            for (int i = 4; i < totalLength; i++)
                buffer[i] = Pick(PasswordAlphabet);

            Shuffle(buffer);
            return new string(buffer);
        }

        /// <summary>Пара «логин + пароль» одним вызовом.</summary>
        public static (string Login, string Password) GeneratePair(IEnumerable<string>? reservedLogins = null)
            => (GenerateLogin(DefaultLoginLength, reservedLogins), GeneratePassword(DefaultPasswordLength));

        /// <summary>Проверка занятости логина без учёта регистра.</summary>
        public static bool IsLoginTaken(string login, IEnumerable<string>? reserved)
            => !string.IsNullOrWhiteSpace(login)
               && reserved != null
               && reserved.Any(x => string.Equals(x, login, StringComparison.OrdinalIgnoreCase));

        // Криптостойкий выбор: Random/Random.Shared предсказуемы по seed и не годятся для секретов.
        private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];

        private static void Shuffle(char[] buffer)
        {
            // Перемешивание Фишера—Йетса на криптостойком ГПСЧ.
            for (int i = buffer.Length - 1; i > 0; i--)
            {
                int j = RandomNumberGenerator.GetInt32(i + 1);
                (buffer[i], buffer[j]) = (buffer[j], buffer[i]);
            }
        }

        private static string BuildLogin(int length)
        {
            var chars = new char[length];
            chars[0] = Pick(LoginFirstAlphabet);   // Steam требует логин, начинающийся с буквы
            for (int i = 1; i < length; i++)
                chars[i] = Pick(LoginRestAlphabet);

            return new string(chars);
        }
    }
}
