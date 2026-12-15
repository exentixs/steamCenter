using System.IO;
using Newtonsoft.Json;

namespace steamCenter.Services
{
    public sealed class AccountGroup
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string ColorHex { get; set; } = "#1A9FFF";
    }

    public sealed class AccountTimerConfig
    {
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime TriggerAtUtc { get; set; }

        public bool ChangeGroup { get; set; }
        public string TargetGroupId { get; set; } = "";

        public bool ChangeDescription { get; set; }
        public string NewDescription { get; set; } = "";

        public AccountTimerConfig Clone() => new()
        {
            IsActive = IsActive,
            CreatedAtUtc = CreatedAtUtc,
            TriggerAtUtc = TriggerAtUtc,
            ChangeGroup = ChangeGroup,
            TargetGroupId = TargetGroupId,
            ChangeDescription = ChangeDescription,
            NewDescription = NewDescription
        };
    }

    public sealed class AccountAssignment
    {
        public string GroupId { get; set; } = "";
        public AccountTimerConfig? Timer { get; set; }
    }

    /// <summary>
    /// Управляет пользовательскими группами аккаунтов и привязанными таймерами.
    /// Хранится в %LocalAppData%\SteamSwitcher\groups.json отдельно от accounts.json.
    /// </summary>
    public sealed class AccountGroupsService
    {
        private sealed class GroupsStore
        {
            public List<AccountGroup> Groups { get; set; } = new();
            public Dictionary<string, AccountAssignment> Assignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private readonly LoggerService _logger;
        private readonly object _lock = new();
        private GroupsStore _store = new();

        public AccountGroupsService(LoggerService logger)
        {
            _logger = logger;
        }

        private static string GroupsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SteamSwitcher", "groups.json");

        public void Load()
        {
            lock (_lock)
            {
                try
                {
                    var file = GroupsFile;
                    if (!File.Exists(file))
                    {
                        _store = new GroupsStore();
                        return;
                    }

                    var json = File.ReadAllText(file);
                    var loaded = JsonConvert.DeserializeObject<GroupsStore>(json) ?? new GroupsStore();
                    loaded.Groups ??= new List<AccountGroup>();

                    var normalizedAssignments = new Dictionary<string, AccountAssignment>(StringComparer.OrdinalIgnoreCase);
                    if (loaded.Assignments != null)
                    {
                        foreach (var kvp in loaded.Assignments)
                        {
                            if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value != null)
                            {
                                kvp.Value.GroupId ??= "";
                                normalizedAssignments[kvp.Key.Trim().ToLowerInvariant()] = kvp.Value;
                            }
                        }
                    }

                    loaded.Assignments = normalizedAssignments;
                    _store = loaded;
                }
                catch (Exception ex)
                {
                    _logger?.Error("Ошибка загрузки групп и таймеров", ex);
                    _store = new GroupsStore();
                }
            }
        }

        private void SaveUnsafe()
        {
            try
            {
                var file = GroupsFile;
                var dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var tempFile = file + ".tmp";
                File.WriteAllText(tempFile, JsonConvert.SerializeObject(_store, Formatting.Indented));
                File.Move(tempFile, file, true);
            }
            catch (Exception ex)
            {
                _logger?.Error("Ошибка сохранения групп и таймеров", ex);
                throw;
            }
        }

        public List<AccountGroup> GetGroups()
        {
            lock (_lock)
            {
                return _store.Groups
                    .Select(g => new AccountGroup { Id = g.Id, Name = g.Name, ColorHex = g.ColorHex })
                    .ToList();
            }
        }

        public AccountGroup? GetGroup(string? groupId)
        {
            if (string.IsNullOrWhiteSpace(groupId)) return null;
            lock (_lock)
            {
                var found = _store.Groups.FirstOrDefault(g => string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase));
                return found == null
                    ? null
                    : new AccountGroup { Id = found.Id, Name = found.Name, ColorHex = found.ColorHex };
            }
        }

        public AccountGroup AddGroup(string name, string colorHex)
        {
            var trimmed = (name ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed))
                throw new ArgumentException("Название группы не может быть пустым.", nameof(name));

            lock (_lock)
            {
                var group = new AccountGroup
                {
                    Id = Guid.NewGuid().ToString("N")[..12],
                    Name = trimmed,
                    ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#1A9FFF" : colorHex.Trim()
                };
                _store.Groups.Add(group);
                SaveUnsafe();
                _logger?.Info($"Создана группа: {group.Name} ({group.Id})");
                return new AccountGroup { Id = group.Id, Name = group.Name, ColorHex = group.ColorHex };
            }
        }

        public bool UpdateGroup(string groupId, string name, string colorHex)
        {
            var trimmed = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(groupId) || string.IsNullOrEmpty(trimmed))
                return false;

            lock (_lock)
            {
                var existing = _store.Groups.FirstOrDefault(g => string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase));
                if (existing == null) return false;

                existing.Name = trimmed;
                existing.ColorHex = string.IsNullOrWhiteSpace(colorHex) ? existing.ColorHex : colorHex.Trim();
                SaveUnsafe();
                _logger?.Info($"Обновлена группа: {existing.Name} ({existing.Id})");
                return true;
            }
        }

        public bool MoveGroup(string groupId, int delta)
        {
            lock (_lock)
            {
                int idx = _store.Groups.FindIndex(g => string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) return false;

                int targetIdx = idx + delta;
                if (targetIdx < 0 || targetIdx >= _store.Groups.Count) return false;

                var item = _store.Groups[idx];
                _store.Groups.RemoveAt(idx);
                _store.Groups.Insert(targetIdx, item);
                SaveUnsafe();
                return true;
            }
        }

        public bool DeleteGroup(string groupId)
        {
            if (string.IsNullOrWhiteSpace(groupId)) return false;

            lock (_lock)
            {
                int removed = _store.Groups.RemoveAll(g => string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase));
                if (removed == 0) return false;

                foreach (var kvp in _store.Assignments)
                {
                    if (string.Equals(kvp.Value.GroupId, groupId, StringComparison.OrdinalIgnoreCase))
                        kvp.Value.GroupId = "";

                    if (kvp.Value.Timer != null && string.Equals(kvp.Value.Timer.TargetGroupId, groupId, StringComparison.OrdinalIgnoreCase))
                    {
                        kvp.Value.Timer.TargetGroupId = "";
                        if (!kvp.Value.Timer.ChangeDescription)
                            kvp.Value.Timer = null;
                        else
                            kvp.Value.Timer.ChangeGroup = false;
                    }
                }

                SaveUnsafe();
                _logger?.Info($"Удалена группа: {groupId}");
                return true;
            }
        }

        public string GetAccountGroupId(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return "";
            lock (_lock)
            {
                var key = accountName.Trim().ToLowerInvariant();
                if (!_store.Assignments.TryGetValue(key, out var assignment))
                    return "";

                if (string.IsNullOrWhiteSpace(assignment.GroupId))
                    return "";

                bool groupExists = _store.Groups.Any(g => string.Equals(g.Id, assignment.GroupId, StringComparison.OrdinalIgnoreCase));
                return groupExists ? assignment.GroupId : "";
            }
        }

        public void SetAccountGroup(string accountName, string? groupId)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return;

            lock (_lock)
            {
                var key = accountName.Trim().ToLowerInvariant();
                var normalizedGroup = string.IsNullOrWhiteSpace(groupId) ? "" : groupId.Trim();
                if (!string.IsNullOrEmpty(normalizedGroup) &&
                    !_store.Groups.Any(g => string.Equals(g.Id, normalizedGroup, StringComparison.OrdinalIgnoreCase)))
                {
                    normalizedGroup = "";
                }

                if (!_store.Assignments.TryGetValue(key, out var assignment))
                {
                    if (string.IsNullOrEmpty(normalizedGroup)) return;
                    assignment = new AccountAssignment();
                    _store.Assignments[key] = assignment;
                }

                assignment.GroupId = normalizedGroup;
                CleanupIfEmptyUnsafe(key, assignment);
                SaveUnsafe();
            }
        }

        public AccountTimerConfig? GetAccountTimer(string accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return null;
            lock (_lock)
            {
                var key = accountName.Trim().ToLowerInvariant();
                if (_store.Assignments.TryGetValue(key, out var assignment) && assignment.Timer is { IsActive: true })
                    return assignment.Timer.Clone();
                return null;
            }
        }

        public void SetAccountTimer(string accountName, AccountTimerConfig? timer)
        {
            if (string.IsNullOrWhiteSpace(accountName)) return;

            lock (_lock)
            {
                var key = accountName.Trim().ToLowerInvariant();
                if (!_store.Assignments.TryGetValue(key, out var assignment))
                {
                    if (timer == null) return;
                    assignment = new AccountAssignment();
                    _store.Assignments[key] = assignment;
                }

                assignment.Timer = timer?.Clone();
                CleanupIfEmptyUnsafe(key, assignment);
                SaveUnsafe();
            }
        }

        public IReadOnlyList<(string AccountName, AccountTimerConfig Timer)> GetActiveTimers()
        {
            lock (_lock)
            {
                var result = new List<(string, AccountTimerConfig)>();
                foreach (var kvp in _store.Assignments)
                {
                    if (kvp.Value.Timer is { IsActive: true })
                        result.Add((kvp.Key, kvp.Value.Timer.Clone()));
                }
                return result;
            }
        }

        public int CountAccountsInGroup(string groupId, IEnumerable<string> knownAccountNames)
        {
            if (string.IsNullOrWhiteSpace(groupId)) return 0;
            lock (_lock)
            {
                int count = 0;
                foreach (var name in knownAccountNames)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var key = name.Trim().ToLowerInvariant();
                    if (_store.Assignments.TryGetValue(key, out var assignment) &&
                        string.Equals(assignment.GroupId, groupId, StringComparison.OrdinalIgnoreCase))
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        private void CleanupIfEmptyUnsafe(string key, AccountAssignment assignment)
        {
            if (string.IsNullOrEmpty(assignment.GroupId) && assignment.Timer == null)
                _store.Assignments.Remove(key);
        }
    }
}
