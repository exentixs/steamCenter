using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using steamCenter.Services;

namespace steamCenter
{
    public partial class GroupsManagerDialog : Window
    {
        private sealed class GroupRowItem
        {
            public string Id { get; init; } = "";
            public string Name { get; init; } = "";
            public string ColorHex { get; init; } = "#1A9FFF";
            public Brush ColorBrush { get; init; } = Brushes.DeepSkyBlue;
            public int AccountCount { get; init; }
            public string CountText => AccountCount == 0
                ? "Нет аккаунтов"
                : $"Аккаунтов: {AccountCount}";
        }

        private readonly AccountGroupsService _groupsService;
        private readonly IReadOnlyList<string> _knownLogins;
        private string? _editingGroupId;

        public bool Changed { get; private set; }

        public GroupsManagerDialog(AccountGroupsService groupsService, IEnumerable<string> knownLogins)
        {
            _groupsService = groupsService;
            _knownLogins = knownLogins.ToList();

            InitializeComponent();
            RefreshGroupsList();
        }

        private void RefreshGroupsList()
        {
            var groups = _groupsService.GetGroups();
            var rows = groups.Select(g =>
            {
                Color c;
                try { c = (Color)ColorConverter.ConvertFromString(g.ColorHex); }
                catch { c = Color.FromRgb(26, 159, 255); }
                var brush = new SolidColorBrush(c);
                brush.Freeze();

                return new GroupRowItem
                {
                    Id = g.Id,
                    Name = g.Name,
                    ColorHex = g.ColorHex,
                    ColorBrush = brush,
                    AccountCount = _groupsService.CountAccountsInGroup(g.Id, _knownLogins)
                };
            }).ToList();

            GroupsListBox.ItemsSource = rows;
            EmptyGroupsText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private string GetSelectedColorHex()
        {
            foreach (var child in ColorSwatchesPanel.Children)
            {
                if (child is RadioButton rb && rb.IsChecked == true && rb.Tag is string hex)
                    return hex;
            }
            return "#1A9FFF";
        }

        private void SelectColorHex(string hex)
        {
            foreach (var child in ColorSwatchesPanel.Children)
            {
                if (child is RadioButton rb && rb.Tag is string tagHex &&
                    string.Equals(tagHex, hex, StringComparison.OrdinalIgnoreCase))
                {
                    rb.IsChecked = true;
                    return;
                }
            }

            if (ColorSwatchesPanel.Children.Count > 0 && ColorSwatchesPanel.Children[0] is RadioButton first)
                first.IsChecked = true;
        }

        private void BeginEdit(string groupId)
        {
            var group = _groupsService.GetGroup(groupId);
            if (group == null) return;

            _editingGroupId = group.Id;
            FormTitleText.Text = $"Редактирование группы «{group.Name}»";
            GroupNameBox.Text = group.Name;
            GroupNameBox.Focus();
            GroupNameBox.SelectAll();
            SelectColorHex(group.ColorHex);

            SubmitGroupBtn.Content = "💾 Сохранить";
            CancelEditBtn.Visibility = Visibility.Visible;
        }

        private void ResetForm()
        {
            _editingGroupId = null;
            FormTitleText.Text = "Новая группа";
            GroupNameBox.Clear();
            SubmitGroupBtn.Content = "➕ Добавить";
            CancelEditBtn.Visibility = Visibility.Collapsed;
        }

        private void SubmitGroup()
        {
            var name = GroupNameBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("Введите название группы.", "Группы", MessageBoxButton.OK, MessageBoxImage.Warning);
                GroupNameBox.Focus();
                return;
            }

            var colorHex = GetSelectedColorHex();
            var existingDuplicate = _groupsService.GetGroups()
                .FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase) &&
                                     !string.Equals(g.Id, _editingGroupId, StringComparison.OrdinalIgnoreCase));
            if (existingDuplicate != null)
            {
                MessageBox.Show($"Группа «{name}» уже существует.", "Группы", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_editingGroupId))
                _groupsService.AddGroup(name, colorHex);
            else
                _groupsService.UpdateGroup(_editingGroupId, name, colorHex);

            Changed = true;
            ResetForm();
            RefreshGroupsList();
        }

        private void SubmitGroupBtn_Click(object sender, RoutedEventArgs e) => SubmitGroup();

        private void GroupNameBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                SubmitGroup();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && !string.IsNullOrEmpty(_editingGroupId))
            {
                ResetForm();
                e.Handled = true;
            }
        }

        private void CancelEditBtn_Click(object sender, RoutedEventArgs e) => ResetForm();

        private void EditGroupBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id)
                BeginEdit(id);
        }

        private void MoveUpBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id && _groupsService.MoveGroup(id, -1))
            {
                Changed = true;
                RefreshGroupsList();
            }
        }

        private void MoveDownBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id && _groupsService.MoveGroup(id, +1))
            {
                Changed = true;
                RefreshGroupsList();
            }
        }

        private void DeleteGroupBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string id) return;
            var group = _groupsService.GetGroup(id);
            if (group == null) return;

            int count = _groupsService.CountAccountsInGroup(id, _knownLogins);
            var msg = count > 0
                ? $"Удалить группу «{group.Name}»?\nАккаунты в ней ({count}) станут «Без группы», а привязанные переходы по таймеру будут отключены."
                : $"Удалить группу «{group.Name}»?";

            if (MessageBox.Show(msg, "Удаление группы", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            if (string.Equals(_editingGroupId, id, StringComparison.OrdinalIgnoreCase))
                ResetForm();

            if (_groupsService.DeleteGroup(id))
            {
                Changed = true;
                RefreshGroupsList();
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }
    }
}
