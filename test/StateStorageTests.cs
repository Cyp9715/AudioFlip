namespace AudioFlip.Tests;

using System.Text.Json;

public sealed class StateStorageTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "AudioFlip.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void LegacySettingsAreImportedWithoutChangingTheirContent()
    {
        var path = Path.Combine(directory, "settings.json");
        var original = new AudioSwitcherState
        {
            RunAtStartupMinimized = false,
            Commands = [new("Playback", AudioDeviceClass.Render, new(KeyModifiers.Control, Key.A), [DeviceReference.Encode("A", "Headset")])],
        };
        var legacy = JsonSerializer.Serialize(original);
        var storage = new JsonFileStateStorage(path, () => legacy);
        Assert.Equal(legacy, JsonSerializer.Serialize(storage.Load()));
        Assert.Equal(legacy, File.ReadAllText(path));
        Assert.Equal(legacy, JsonSerializer.Serialize(new JsonFileStateStorage(path, () => throw new Exception()).Load()));
    }

    [Fact]
    public void SettingsLargerThanEightKilobytesRoundTrip()
    {
        var path = Path.Combine(directory, "settings.json");
        var state = new AudioSwitcherState
        {
            Commands = Enumerable.Range(0, 200)
                .Select(index => new Command($"Command {index}", AudioDeviceClass.Render, devices: [DeviceReference.Encode($"ID-{index}", "Device")]))
                .ToList(),
        };
        var storage = new JsonFileStateStorage(path);
        storage.Save(state);
        Assert.True(new FileInfo(path).Length > 8192);
        Assert.Equal(JsonSerializer.Serialize(state), JsonSerializer.Serialize(storage.Load()));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"DarkTheme\":true}")]
    [InlineData("{\"Commands\":null}")]
    [InlineData("{\"Commands\":[null]}")]
    public void InvalidCurrentSettingsRecoverThePreviousCompleteSave(string corrupt)
    {
        var path = Path.Combine(directory, "settings.json");
        var storage = new JsonFileStateStorage(path);
        storage.Save(new() { DarkTheme = false });
        storage.Save(new() { DarkTheme = true });
        File.WriteAllText(path, corrupt);
        Assert.False(storage.Load().DarkTheme);
        Assert.False(JsonSerializer.Deserialize<AudioSwitcherState>(File.ReadAllText(path))!.DarkTheme);
        storage.Save(new() { DarkTheme = true });
        File.WriteAllText(path, "{");
        Assert.False(new JsonFileStateStorage(path).Load().DarkTheme);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingMisplacedPortableBackupPreservesBothFiles(bool saveWhileRunning)
    {
        var path = Path.Combine(directory, "settings.json");
        var storage = new JsonFileStateStorage(path);
        storage.Save(new() { DarkTheme = false });
        storage.Save(new() { DarkTheme = true });
        var previous = File.ReadAllBytes(path + ".bak");
        var portable = new SettingsBackup
        {
            Settings = new() { Commands = [new("Output", AudioDeviceClass.Render), new("Input", AudioDeviceClass.Capture)] },
        };
        File.WriteAllText(path, portable.ToJson());
        var misplaced = File.ReadAllBytes(path);

        if (saveWhileRunning)
            storage.Save(new() { DarkTheme = true });
        else
            Assert.False(storage.Load().DarkTheme);

        Assert.Equal(previous, File.ReadAllBytes(path + ".bak"));
        var kept = Assert.Single(Directory.GetFiles(directory, "settings.json.unrecognized-*.json"));
        Assert.Equal(misplaced, File.ReadAllBytes(kept));
        Assert.Equal(saveWhileRunning, storage.Load().DarkTheme);
    }

    [Fact]
    public void MissingPrimarySettingsRecoverTheBackup()
    {
        var path = Path.Combine(directory, "settings.json");
        var storage = new JsonFileStateStorage(path);
        storage.Save(new() { DarkTheme = false });
        storage.Save(new() { DarkTheme = true });
        File.Delete(path);
        Assert.False(storage.Load().DarkTheme);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    public void InvalidSettingsWithoutABackupAreNeverSilentlyOverwritten(string contents)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, contents);
        Assert.Throws<AudioSwitcherException>(() => new JsonFileStateStorage(path).Load());
        Assert.Equal(contents, File.ReadAllText(path));
    }

    [Fact]
    public void SaveCleansUpTemporaryFilesAndKeepsThePreviousVersion()
    {
        var path = Path.Combine(directory, "settings.json");
        var storage = new JsonFileStateStorage(path);
        storage.Save(new() { DarkTheme = false });
        storage.Save(new() { DarkTheme = true });
        Assert.True(storage.Load().DarkTheme);
        Assert.False(JsonSerializer.Deserialize<AudioSwitcherState>(File.ReadAllText(path + ".bak"))!.DarkTheme);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }

    [Fact]
    public void CorruptionAfterLoadingDoesNotReplaceTheGoodBackupOnSave()
    {
        var path = Path.Combine(directory, "settings.json");
        var storage = new JsonFileStateStorage(path);
        storage.Save(new() { DarkTheme = false });
        storage.Save(new() { DarkTheme = true });
        File.WriteAllText(path, "{");
        storage.Save(new() { DarkTheme = true });
        Assert.False(JsonSerializer.Deserialize<AudioSwitcherState>(File.ReadAllText(path + ".bak"))!.DarkTheme);
    }

    [Fact]
    public void ImportRestorePointIsPortableAndSurvivesOrdinarySaves()
    {
        var storage = new JsonFileStateStorage(Path.Combine(directory, "settings.json"));
        var original = new AudioSwitcherState
        {
            DarkTheme = false,
            Commands = [new("Output", AudioDeviceClass.Render), new("Input", AudioDeviceClass.Capture)],
        };
        storage.SaveImportBackup(original);
        storage.Save(new() { DarkTheme = true });
        storage.Save(new() { DarkTheme = true });
        var restored = SettingsBackup.Parse(File.ReadAllText(Path.Combine(directory, "settings.before-import.json")));
        Assert.False(restored.Settings.DarkTheme);
        Assert.Equal(2, restored.Settings.Commands.Count);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
