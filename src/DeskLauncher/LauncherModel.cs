using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace DeskLauncher;

internal sealed class LauncherItem
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string LaunchPath { get; set; } = "";
    public bool IncludeInGroup { get; set; } = true;
    public int DelaySeconds { get; set; }
}

internal sealed class LauncherProfile
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public List<LauncherItem> Items { get; set; } = [];
}

internal sealed class LauncherStore
{
    internal const int MaxDelaySeconds = 300;

    private static readonly Guid DefaultProfileId = new("87bdc534-3e14-4747-824b-eed010ba7e2a");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _dataDirectory;
    private readonly string _manifestPath;
    private readonly string _shortcutsDirectory;
    private LauncherState _state;

    public LauncherStore(string? dataDirectory = null)
    {
        _dataDirectory = Path.GetFullPath(dataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskLauncher"));
        _manifestPath = Path.Combine(_dataDirectory, "items.json");
        _shortcutsDirectory = Path.Combine(_dataDirectory, "shortcuts");
        _state = ReadState();
    }

    public IReadOnlyList<LauncherProfile> Profiles => _state.Profiles.AsReadOnly();
    public LauncherProfile ActiveProfile => _state.Profiles.First(profile => profile.Id == _state.ActiveProfileId);
    public IReadOnlyList<LauncherItem> Items => ActiveProfile.Items.AsReadOnly();

    public LauncherProfile CreateProfile(string name)
    {
        LauncherProfile profile = new() { Id = Guid.NewGuid(), Name = ValidateProfileName(name) };
        CommitProfiles([.. _state.Profiles, profile], profile.Id);
        return profile;
    }

    public LauncherProfile DuplicateProfile(LauncherProfile profile, string name)
    {
        EnsureKnownProfile(profile);
        LauncherProfile duplicate = new() { Id = Guid.NewGuid(), Name = ValidateProfileName(name) };
        List<string> copiedPaths = [];

        try
        {
            foreach (LauncherItem item in profile.Items)
            {
                Guid id = Guid.NewGuid();
                string launchPath = item.LaunchPath;
                if (IsManagedShortcut(item.Id, item.SourcePath, item.LaunchPath))
                {
                    string copySource = File.Exists(item.LaunchPath) ? item.LaunchPath : item.SourcePath;
                    if (File.Exists(copySource))
                    {
                        launchPath = PrepareLaunchPath(id, copySource, isShortcut: true);
                        copiedPaths.Add(launchPath);
                    }
                    else
                    {
                        launchPath = NewManagedShortcutPath(id, item.SourcePath);
                    }
                }

                duplicate.Items.Add(new LauncherItem
                {
                    Id = id,
                    Name = item.Name,
                    SourcePath = item.SourcePath,
                    LaunchPath = launchPath,
                    IncludeInGroup = item.IncludeInGroup,
                    DelaySeconds = item.DelaySeconds
                });
            }

            CommitProfiles([.. _state.Profiles, duplicate], duplicate.Id);
            return duplicate;
        }
        catch
        {
            foreach (string copiedPath in copiedPaths)
            {
                TryDelete(copiedPath);
            }

            throw;
        }
    }

    public void SelectProfile(LauncherProfile profile)
    {
        EnsureKnownProfile(profile);
        if (profile.Id != _state.ActiveProfileId)
        {
            CommitProfiles(_state.Profiles, profile.Id);
        }
    }

    public void RenameProfile(LauncherProfile profile, string name)
    {
        EnsureKnownProfile(profile);
        name = ValidateProfileName(name, profile);
        if (profile.Name == name)
        {
            return;
        }

        string previous = profile.Name;
        profile.Name = name;
        SaveOrRollback(() => profile.Name = previous);
    }

    public void RemoveProfile(LauncherProfile profile)
    {
        int index = EnsureKnownProfile(profile);
        if (_state.Profiles.Count == 1)
        {
            throw new InvalidOperationException("请至少保留一份启动清单。");
        }

        List<LauncherProfile> updatedProfiles = [.. _state.Profiles];
        updatedProfiles.RemoveAt(index);
        Guid activeId = profile.Id == _state.ActiveProfileId
            ? updatedProfiles[Math.Min(index, updatedProfiles.Count - 1)].Id
            : _state.ActiveProfileId;
        CommitProfiles(updatedProfiles, activeId);
        foreach (LauncherItem item in profile.Items)
        {
            DeleteManagedShortcut(item.Id, item.SourcePath, item.LaunchPath);
        }
    }

    public static bool IsSupported(string path)
    {
        return Directory.Exists(path) || (IsSupportedExtension(path) && File.Exists(path));
    }

    public (int Added, int Duplicates, IReadOnlyList<string> Errors) AddPaths(IEnumerable<string> paths)
    {
        LauncherProfile profile = ActiveProfile;
        List<LauncherItem> updatedItems = [.. profile.Items];
        HashSet<string> sourcePaths = new(profile.Items.Select(item => item.SourcePath), StringComparer.OrdinalIgnoreCase);
        List<string> copiedPaths = [];
        List<string> errors = [];
        int duplicates = 0;

        try
        {
            foreach (string input in paths)
            {
                try
                {
                    var (source, name, isShortcut) = DescribePath(input);
                    if (sourcePaths.Contains(source))
                    {
                        duplicates++;
                        continue;
                    }

                    Guid id = Guid.NewGuid();
                    string launchPath = PrepareLaunchPath(id, source, isShortcut);
                    if (isShortcut)
                    {
                        copiedPaths.Add(launchPath);
                    }

                    updatedItems.Add(new LauncherItem
                    {
                        Id = id,
                        Name = name,
                        SourcePath = source,
                        LaunchPath = launchPath
                    });
                    sourcePaths.Add(source);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                   ArgumentException or NotSupportedException)
                {
                    errors.Add($"{input}：{exception.Message}");
                }
            }

            int added = updatedItems.Count - profile.Items.Count;
            if (added > 0)
            {
                SaveProfileItems(profile, updatedItems);
            }

            return (added, duplicates, errors);
        }
        catch
        {
            foreach (string copiedPath in copiedPaths)
            {
                TryDelete(copiedPath);
            }

            throw;
        }
    }

    public void Remove(LauncherItem item)
    {
        LauncherProfile profile = ActiveProfile;
        int index = profile.Items.IndexOf(item);
        if (index < 0)
        {
            return;
        }

        List<LauncherItem> updatedItems = [.. profile.Items];
        updatedItems.RemoveAt(index);
        SaveProfileItems(profile, updatedItems);
        DeleteManagedShortcut(item.Id, item.SourcePath, item.LaunchPath);
    }

    public void SetIncluded(LauncherItem item, bool included)
    {
        if (!ActiveProfile.Items.Contains(item) || item.IncludeInGroup == included)
        {
            return;
        }

        bool previous = item.IncludeInGroup;
        item.IncludeInGroup = included;
        SaveOrRollback(() => item.IncludeInGroup = previous);
    }

    public void SetDelay(LauncherItem item, int seconds)
    {
        if (seconds is < 0 or > MaxDelaySeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), $"等待时间须在 0 到 {MaxDelaySeconds} 秒之间。");
        }

        if (!ActiveProfile.Items.Contains(item) || item.DelaySeconds == seconds)
        {
            return;
        }

        int previous = item.DelaySeconds;
        item.DelaySeconds = seconds;
        SaveOrRollback(() => item.DelaySeconds = previous);
    }

    public void Move(LauncherItem item, int offset)
    {
        List<LauncherItem> items = ActiveProfile.Items;
        int index = items.IndexOf(item);
        long newIndex = (long)index + offset;
        if (index >= 0 && newIndex >= 0 && newIndex < items.Count)
        {
            MoveTo(item, (int)newIndex);
        }
    }

    public void MoveTo(LauncherItem item, int newIndex)
    {
        LauncherProfile profile = ActiveProfile;
        int index = profile.Items.IndexOf(item);
        if (index < 0 || index == newIndex || newIndex < 0 || newIndex >= profile.Items.Count)
        {
            return;
        }

        List<LauncherItem> updatedItems = [.. profile.Items];
        updatedItems.RemoveAt(index);
        updatedItems.Insert(newIndex, item);
        SaveProfileItems(profile, updatedItems);
    }

    public void ReplacePath(LauncherItem item, string path)
    {
        List<LauncherItem> items = ActiveProfile.Items;
        if (!items.Contains(item))
        {
            return;
        }

        var (source, name, isShortcut) = DescribePath(path);
        if (items.Any(other => other != item && PathsEqual(other.SourcePath, source)))
        {
            throw new ArgumentException("当前清单已经添加了这个启动入口。");
        }

        string previousName = item.Name;
        string previousSource = item.SourcePath;
        string previousLaunchPath = item.LaunchPath;
        string launchPath = PrepareLaunchPath(item.Id, source, isShortcut);
        item.Name = name;
        item.SourcePath = source;
        item.LaunchPath = launchPath;
        SaveOrRollback(() =>
        {
            item.Name = previousName;
            item.SourcePath = previousSource;
            item.LaunchPath = previousLaunchPath;
            if (isShortcut)
            {
                TryDelete(launchPath);
            }
        });

        if (!PathsEqual(previousLaunchPath, launchPath))
        {
            DeleteManagedShortcut(item.Id, previousSource, previousLaunchPath);
        }
    }

    public static void Launch(LauncherItem item)
    {
        if (!Path.Exists(item.LaunchPath))
        {
            throw new FileNotFoundException($"找不到启动入口：{item.LaunchPath}", item.LaunchPath);
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = item.LaunchPath,
                WorkingDirectory = Path.GetDirectoryName(item.LaunchPath) ?? "",
                UseShellExecute = true
            });
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException($"无法启动 {item.Name}。{exception.Message}", exception);
        }
    }

    private static (string Path, string Name, bool IsShortcut) DescribePath(string path)
    {
        string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        bool isDirectory = Directory.Exists(source);
        if (!isDirectory && (!IsSupportedExtension(source) || !File.Exists(source)))
        {
            throw new ArgumentException("找不到项目，或文件类型不受支持。");
        }

        bool isShortcut = !isDirectory && IsShortcutPath(source);
        if (Environment.ProcessPath is string executable &&
            (PathsEqual(source, executable) || (isShortcut && DesktopShortcuts.PointsToExecutable(source, executable))))
        {
            throw new ArgumentException("这是启动器自己的入口。");
        }

        string name = isDirectory ? Path.GetFileName(source) : Path.GetFileNameWithoutExtension(source);
        return (source, name.Length == 0 ? source : name, isShortcut);
    }

    private static bool IsSupportedExtension(string path)
    {
        return IsShortcutPath(path) || PathsEqual(Path.GetExtension(path), ".exe");
    }

    private static bool IsShortcutPath(string path)
    {
        string extension = Path.GetExtension(path);
        return PathsEqual(extension, ".lnk") || PathsEqual(extension, ".url");
    }

    private static bool PathsEqual(string? first, string? second)
    {
        return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }

    private string PrepareLaunchPath(Guid id, string source, bool isShortcut)
    {
        if (!isShortcut)
        {
            return source;
        }

        Directory.CreateDirectory(_shortcutsDirectory);
        string managedPath = NewManagedShortcutPath(id, source);
        try
        {
            File.Copy(source, managedPath);
            FileAttributes attributes = File.GetAttributes(managedPath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(managedPath, attributes & ~FileAttributes.ReadOnly);
            }

            return managedPath;
        }
        catch
        {
            TryDelete(managedPath);
            throw;
        }
    }

    private string NewManagedShortcutPath(Guid id, string source)
    {
        return Path.Combine(_shortcutsDirectory, $"{id:N}-{Guid.NewGuid():N}{Path.GetExtension(source)}");
    }

    private bool IsManagedShortcut(Guid id, string source, string launchPath)
    {
        if (!IsShortcutPath(source) || !PathsEqual(Path.GetDirectoryName(launchPath), _shortcutsDirectory) ||
            !PathsEqual(Path.GetExtension(launchPath), Path.GetExtension(source)))
        {
            return false;
        }

        string name = Path.GetFileNameWithoutExtension(launchPath);
        string idPrefix = id.ToString("N");
        bool matchesOldCopy = PathsEqual(name, idPrefix);
        bool matchesStagedCopy = name.StartsWith($"{idPrefix}-", StringComparison.OrdinalIgnoreCase) &&
                                 Guid.TryParseExact(name.AsSpan(idPrefix.Length + 1), "N", out _);
        return matchesOldCopy || matchesStagedCopy;
    }

    private void DeleteManagedShortcut(Guid id, string source, string launchPath)
    {
        if (IsManagedShortcut(id, source, launchPath) &&
            !_state.Profiles.SelectMany(profile => profile.Items).Any(item => PathsEqual(item.LaunchPath, launchPath)))
        {
            TryDelete(launchPath);
        }
    }

    private int EnsureKnownProfile(LauncherProfile profile)
    {
        int index = _state.Profiles.IndexOf(profile);
        if (index < 0)
        {
            throw new ArgumentException("该启动清单已不存在。", nameof(profile));
        }

        return index;
    }

    private string ValidateProfileName(string name, LauncherProfile? current = null)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Any(char.IsControl))
        {
            throw new ArgumentException("请输入有效的清单名称。");
        }

        if (_state.Profiles.Any(profile => profile != current &&
                                           string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("已存在同名的启动清单。");
        }

        return name;
    }

    private void CommitProfiles(List<LauncherProfile> profiles, Guid activeProfileId)
    {
        LauncherState state = new() { Profiles = profiles, ActiveProfileId = activeProfileId };
        SaveState(state);
        _state = state;
    }

    private void SaveProfileItems(LauncherProfile profile, List<LauncherItem> items)
    {
        List<LauncherItem> previous = profile.Items;
        profile.Items = items;
        SaveOrRollback(() => profile.Items = previous);
    }

    private void SaveOrRollback(Action rollback)
    {
        try
        {
            SaveState(_state);
        }
        catch
        {
            rollback();
            throw;
        }
    }

    private static LauncherState DefaultState(List<LauncherItem> items)
    {
        return new LauncherState
        {
            ActiveProfileId = DefaultProfileId,
            Profiles = [new LauncherProfile { Id = DefaultProfileId, Name = "常用软件", Items = items }]
        };
    }

    private LauncherState ReadState()
    {
        try
        {
            using FileStream stream = new(_manifestPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using JsonDocument document = JsonDocument.Parse(stream);
            JsonElement root = document.RootElement;
            LauncherState? state = root.ValueKind == JsonValueKind.Array
                ? DefaultState(root.Deserialize<List<LauncherItem>>(JsonOptions)!)
                : root.Deserialize<LauncherState>(JsonOptions);
            if (state is null || state.Profiles is null || state.Profiles.Count == 0)
            {
                throw new JsonException("启动清单记录无效。");
            }

            ValidateState(state);
            return state;
        }
        catch (FileNotFoundException)
        {
            return DefaultState([]);
        }
        catch (DirectoryNotFoundException)
        {
            return DefaultState([]);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"无法读取启动列表。请检查 {_manifestPath}。", exception);
        }
    }

    private static void ValidateState(LauncherState state)
    {
        HashSet<Guid> profileIds = [];
        HashSet<Guid> itemIds = [];
        HashSet<string> profileNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (LauncherProfile profile in state.Profiles)
        {
            if (profile is null || profile.Id == Guid.Empty || !profileIds.Add(profile.Id) ||
                string.IsNullOrWhiteSpace(profile.Name) || !profileNames.Add(profile.Name) || profile.Items is null)
            {
                throw new JsonException("启动清单记录无效。");
            }

            HashSet<string> sourcePaths = new(StringComparer.OrdinalIgnoreCase);
            foreach (LauncherItem item in profile.Items)
            {
                if (item is null || item.Id == Guid.Empty || !itemIds.Add(item.Id) ||
                    string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.SourcePath) ||
                    string.IsNullOrWhiteSpace(item.LaunchPath) || !Path.IsPathFullyQualified(item.SourcePath) ||
                    !Path.IsPathFullyQualified(item.LaunchPath) || !sourcePaths.Add(item.SourcePath) ||
                    item.DelaySeconds is < 0 or > MaxDelaySeconds)
                {
                    throw new JsonException("项目记录无效。");
                }
            }
        }

        if (!profileIds.Contains(state.ActiveProfileId))
        {
            throw new JsonException("当前启动清单无效。");
        }
    }

    private void SaveState(LauncherState state)
    {
        Directory.CreateDirectory(_dataDirectory);
        string temporaryPath = Path.Combine(_dataDirectory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, _manifestPath, overwrite: true);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    internal static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class LauncherState
    {
        public Guid ActiveProfileId { get; set; }
        public List<LauncherProfile> Profiles { get; set; } = [];
    }
}


internal static class DesktopShortcuts
{
    public static string Create(string desktopDirectory, string displayName, string executable, string arguments)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("快捷方式名称无效。", nameof(displayName));
        }

        desktopDirectory = Path.GetFullPath(desktopDirectory);
        executable = Path.GetFullPath(executable);
        Directory.CreateDirectory(desktopDirectory);
        string temporaryPath = Path.Combine(desktopDirectory, $"DeskLauncher-{Guid.NewGuid():N}.lnk");
        bool temporaryCreated = false;
        try
        {
            for (int suffix = 1; ; suffix++)
            {
                string fileName = suffix == 1 ? displayName : $"{displayName} ({suffix})";
                string candidate = Path.Combine(desktopDirectory, $"{fileName}.lnk");
                if (Path.Exists(candidate))
                {
                    if (ReadShortcut(candidate) is { } existing &&
                        string.Equals(existing.Target, executable, StringComparison.OrdinalIgnoreCase) &&
                        existing.Arguments == arguments)
                    {
                        return candidate;
                    }

                    continue;
                }

                if (!temporaryCreated)
                {
                    WriteShortcut(temporaryPath, executable, arguments, displayName);
                    temporaryCreated = true;
                }

                try
                {
                    File.Move(temporaryPath, candidate);
                    return candidate;
                }
                catch (IOException) when (Path.Exists(candidate))
                {
                    // Someone created this desktop entry while the new shortcut was being prepared.
                }
            }
        }
        finally
        {
            LauncherStore.TryDelete(temporaryPath);
        }
    }

    internal static bool PointsToExecutable(string shortcutPath, string executable)
    {
        return string.Equals(Path.GetExtension(shortcutPath), ".lnk", StringComparison.OrdinalIgnoreCase) &&
               ReadShortcut(shortcutPath) is { } shortcut &&
               string.Equals(shortcut.Target, executable, StringComparison.OrdinalIgnoreCase);
    }

    private static (string Target, string Arguments)? ReadShortcut(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            shell = CreateShell();
            shortcut = ((dynamic)shell).CreateShortcut(path);
            dynamic properties = shortcut!;
            return ((string)properties.TargetPath, (string)properties.Arguments);
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            Release(shortcut);
            Release(shell);
        }
    }

    private static void WriteShortcut(string path, string executable, string arguments, string description)
    {
        object? shell = null;
        object? shortcut = null;
        try
        {
            shell = CreateShell();
            shortcut = ((dynamic)shell).CreateShortcut(path);
            dynamic properties = shortcut!;
            properties.TargetPath = executable;
            properties.Arguments = arguments;
            properties.WorkingDirectory = Path.GetDirectoryName(executable) ?? "";
            properties.Description = description;
            properties.IconLocation = $"{executable},0";
            properties.Save();
        }
        finally
        {
            Release(shortcut);
            Release(shell);
        }
    }

    private static object CreateShell()
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows 快捷方式服务不可用。");
        return Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("无法连接 Windows 快捷方式服务。");
    }

    private static void Release(object? instance)
    {
        if (instance is not null && Marshal.IsComObject(instance))
        {
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
