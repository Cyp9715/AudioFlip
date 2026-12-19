namespace AudioFlip;

using System.Text.Json;

public sealed class JsonFileStateStorage : IStateStorage
{
    private readonly string path;
    private readonly string importBackupPath;
    private readonly Func<string?>? readLegacySettings;

    public JsonFileStateStorage(string path, Func<string?>? readLegacySettings = null)
    {
        this.path = Path.GetFullPath(path);
        importBackupPath = Path.Combine(Path.GetDirectoryName(this.path)!, "settings.before-import.json");
        this.readLegacySettings = readLegacySettings;
    }

    public void ValidateExportPath(string destination)
    {
        var fullPath = Path.GetFullPath(destination).TrimEnd(' ', '.');
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            fullPath = Path.GetFullPath(fullPath[4..]);

        if (string.Equals(fullPath, path, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fullPath, path + ".bak", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fullPath, importBackupPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new AudioSwitcherException("Choose a different export file. AudioFlip uses this path for settings or automatic backups.");
        }
    }

    public AudioSwitcherState Load()
    {
        if (File.Exists(path))
        {
            try
            {
                return Read(path);
            }
            catch (Exception e) when (e is JsonException or InvalidDataException)
            {
                if (File.Exists(path + ".bak"))
                    return RecoverBackup();
                throw new AudioSwitcherException($"Saved settings at '{path}' are invalid. Restore a backup before restarting AudioFlip.");
            }
        }

        if (File.Exists(path + ".bak"))
            return RecoverBackup();

        var legacy = readLegacySettings?.Invoke();
        if (string.IsNullOrWhiteSpace(legacy))
            return new();

        var state = Deserialize(legacy);
        Save(state);
        return state;
    }

    public void Save(AudioSwitcherState state)
    {
        Validate(state);

        // Never rotate corrupt data over the last known-good backup, including
        // when a file was damaged after the application loaded it.
        string? previousFile = null;
        if (File.Exists(path))
        {
            try
            {
                Read(path);
                previousFile = path + ".bak";
            }
            catch (Exception e) when (e is JsonException or InvalidDataException)
            {
                previousFile = UnrecognizedFilePath();
            }
        }

        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(state), previousFile);
    }

    public void SaveImportBackup(AudioSwitcherState state)
    {
        var backup = new SettingsBackup { Settings = SettingsBackup.Copy(state) };
        AtomicFile.WriteAllText(importBackupPath, backup.ToJson());
    }

    private AudioSwitcherState RecoverBackup()
    {
        var recovered = Read(path + ".bak");
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(recovered), UnrecognizedFilePath());
        return recovered;
    }

    // A misplaced portable backup can still be imported. Preserve the original
    // bytes separately when replacing an invalid primary, even during recovery.
    private string UnrecognizedFilePath() => $"{path}.unrecognized-{Guid.NewGuid():N}.json";

    private static AudioSwitcherState Read(string path)
    {
        // A CLI process can read the last complete snapshot while the UI
        // atomically replaces it with the next one.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return Deserialize(reader.ReadToEnd());
    }

    private static AudioSwitcherState Deserialize(string json)
    {
        var state = JsonSerializer.Deserialize<AudioSwitcherState>(json);
        Validate(state);
        return state!;
    }

    private static void Validate(AudioSwitcherState? state)
    {
        if (state?.Commands == null || state.Commands.Any(command =>
            command == null || command.Name == null || command.Hotkey == null
            || command.Devices == null || command.Devices.Any(device => device == null)))
        {
            throw new InvalidDataException("Saved settings contain an invalid command.");
        }
    }
}
