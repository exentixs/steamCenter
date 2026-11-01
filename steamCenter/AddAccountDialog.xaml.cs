using System.Windows;
using System.Windows.Controls;

namespace steamCenter
{
    public partial class AddAccountDialog : Window
    {
        public AccountData? ResultData { get; private set; }

        /// <summary>Логины, которые уже заняты (аккаунты приложения, хранилище паролей, loginusers.vdf).</summary>
        private readonly IReadOnlyList<string> _reservedLogins;

        // Защита от рекурсии: PasswordBox.PasswordChanged и PasswordPlainBox.TextChanged
        // могут вызывать друг друга при синхронизации.
        private bool _syncingPassword;

        public class AccountData
        {
            public string Login { get; set; } = "";
            public string Password { get; set; } = "";
            public string Email { get; set; } = "";
            public string EmailPassword { get; set; } = "";
            public string Description { get; set; } = "";
            public bool AutoCopyConfig { get; set; }
        }

        // Обратная совместимость: старые вызовы без списка занятых логинов продолжают работать.
        public AddAccountDialog() : this(null) { }

        public AddAccountDialog(IEnumerable<string>? reservedLogins)
        {
            InitializeComponent();

            _reservedLogins = reservedLogins?
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList() ?? new List<string>();

            ShowPasswordToggle.Checked += (s, e) => SyncPasswordVisibility();
            ShowPasswordToggle.Unchecked += (s, e) => SyncPasswordVisibility();

            // Единый источник истины — PasswordBox.Password (его читает SaveButton_Click).
            // Текстовое поле только отображает и редактирует копию.
            PasswordPlainBox.TextChanged += PasswordPlainBox_TextChanged;
            PasswordBox.PasswordChanged += PasswordBox_PasswordChanged;
        }

        /// <summary>Переключает видимость пароля и переносит текст в активный контрол.</summary>
        private void SyncPasswordVisibility()
        {
            bool show = ShowPasswordToggle.IsChecked == true;
            _syncingPassword = true;

            try
            {
                if (show)
                {
                    PasswordPlainBox.Text = PasswordBox.Password;
                    PasswordPlainBox.Visibility = Visibility.Visible;
                    PasswordBox.Visibility = Visibility.Collapsed;
                    ShowPasswordToggle.Content = "Скрыть";

                    PasswordPlainBox.Focus();
                    PasswordPlainBox.CaretIndex = PasswordPlainBox.Text.Length;
                }
                else
                {
                    PasswordBox.Password = PasswordPlainBox.Text;
                    PasswordPlainBox.Visibility = Visibility.Collapsed;
                    PasswordBox.Visibility = Visibility.Visible;
                    ShowPasswordToggle.Content = "Показать";
                }
            }
            finally
            {
                _syncingPassword = false;
            }
        }

        // Пользователь правит пароль в открытом виде — держим PasswordBox актуальным.
        private void PasswordPlainBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingPassword) return;

            _syncingPassword = true;
            try { PasswordBox.Password = PasswordPlainBox.Text; }
            finally { _syncingPassword = false; }
        }

        // Пароль меняется в скрытом поле (например, автозаполнение) — обновляем открытое.
        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (_syncingPassword) return;
            if (PasswordPlainBox.Visibility != Visibility.Visible) return;

            _syncingPassword = true;
            try { PasswordPlainBox.Text = PasswordBox.Password; }
            finally { _syncingPassword = false; }
        }

        /// <summary>Генерирует уникальные логин и пароль, заполняет поля и сразу показывает пароль.</summary>
        private void GenerateBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var (login, password) = CredentialGenerator.GeneratePair(_reservedLogins);

                LoginBox.Text = login;
                PasswordBox.Password = password;

                // Пользователь должен увидеть сгенерированный пароль, чтобы сохранить его в Steam.
                ShowPasswordToggle.IsChecked = true;
                SyncPasswordVisibility();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось сгенерировать данные: {ex.Message}", "Ошибка",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(LoginBox.Text))
            {
                MessageBox.Show("Введите логин!", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ResultData = new AccountData
            {
                Login = LoginBox.Text.Trim(),
                Password = PasswordBox.Password,
                Email = EmailBox.Text,
                EmailPassword = EmailPasswordBox.Password,
                Description = DescriptionBox.Text,
                AutoCopyConfig = AutoCopyCheck.IsChecked == true
            };
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
