namespace AudioFlip.Tests;

public sealed class AudioPageTests
{
    [Fact]
    public async Task RematchedSelectionAndDisconnectedDevicesSurviveHotkeyEdits()
    {
        var missing = DeviceReference.Encode("C", "Disconnected");
        var services = new TestServices(new Command("Playback", AudioDeviceClass.Render, devices: [DeviceReference.Encode("A", "Headset"), missing]));
        using var page = services.CreatePage();
        var selected = new List<object>();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false, selected);
        page.Devices.Add(new() { Id = "B", FullName = "Headset", IsEnabled = true });
        await page.LoadCommandAsync(page.SelectedCommand);
        Assert.Equal("B", Assert.IsType<AudioDeviceViewModel>(Assert.Single(selected)).Id);
        page.SetHotkey(new(KeyModifiers.Control, Key.A));
        page.SaveSelectedCommand();
        var saved = services.Switcher.Commands.Single(x => x.Name == "Playback");
        Assert.Contains(missing, saved.Devices);
        Assert.Contains(DeviceReference.Encode("B", "Headset"), saved.Devices);
    }

    [Fact]
    public async Task ReopenedPageCopiesTheSavedHotkeyOrderAndRefreshesAfterEdits()
    {
        var key = new Hotkey(KeyModifiers.Control, Key.A);
        var s = new TestServices(new Command("Desk", AudioDeviceClass.Render, key,
            [DeviceReference.Encode("A", "Alpha"), DeviceReference.Encode("C", "Charlie"),
             DeviceReference.Encode("B", "Bravo")]));
        s.Audio.Devices = [new("A", "Alpha"), new("B", "Bravo"), new("C", "Charlie")];
        using var page = s.CreatePage();
        var selected = new List<object>();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false, selected);
        foreach (var device in s.Audio.Devices)
            page.Devices.Add(new() { Id = device.Id, FullName = device.Name, IsEnabled = true });
        await page.LoadCommandAsync(page.SelectedCommand);
        Assert.Equal($"AudioFlip {page.GetCmdArgs()}", page.Command);

        s.Audio.Defaults[AudioDeviceRoleType.Default] = "A";
        await s.Switcher.ExecuteCommandByHotkeyAsync(key);
        Assert.Equal("C", s.Audio.Defaults[AudioDeviceRoleType.Default]);
        s.Audio.Defaults[AudioDeviceRoleType.Default] = "A";
        await new CLI(s.Audio, s.Storage, new NoNotificationService()).RunAsync(page.GetCmdArgs());
        Assert.Equal("C", s.Audio.Defaults[AudioDeviceRoleType.Default]);

        selected.Remove(page.Devices.Single(x => x.Id == "C"));
        page.DeviceSelectionChanged();
        Assert.Equal(CLI.BuildCommand(AudioDeviceClass.Render, s.Audio.Devices[..2]), page.Command);
    }

    [Theory]
    [InlineData(AudioDeviceRoleType.Default)]
    [InlineData(AudioDeviceRoleType.Communications)]
    public async Task ContextMenuReportsARejectedDeviceChange(AudioDeviceRoleType role)
    {
        var s = new TestServices();
        s.Audio.FailDefaultChange = s.Audio.FailCommunicationChange = true;
        using var page = s.CreatePage();
        await page.SetAsDefaultAsync("A", role);
        Assert.Contains("could not be changed", Assert.Single(s.IO.Messages));
    }

    [Fact]
    public async Task AutomaticRemovalDoesNotOverwriteTheSavedSelection()
    {
        var reference = DeviceReference.Encode("A", "Headset");
        var services = new TestServices(new Command("Playback", AudioDeviceClass.Render, devices: [reference]));
        using var page = services.CreatePage();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        page.Devices.Add(new() { Id = "A", FullName = "Headset", IsEnabled = true });
        page.FilteredDevices.CollectionChanged += (_, _) => page.DeviceSelectionChanged();
        page.Devices.Clear();
        Assert.Equal(new[] { reference }, services.Switcher.Commands.Single(x => x.Name == "Playback").Devices);
        Assert.Equal(0, services.Storage.Saves);
    }

    [Fact]
    public async Task WhitespaceInRenameDoesNotDisconnectTheViewModelFromItsCommand()
    {
        var services = new TestServices(new Command("Playback", AudioDeviceClass.Render));
        using var page = services.CreatePage();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        services.IO.NextInput = "  Speakers  ";
        await page.RenameAsync();
        Assert.Equal("Speakers", page.SelectedCommand.Name);
        page.SetHotkey(new(KeyModifiers.Control, Key.A));
        Assert.Equal(new(KeyModifiers.Control, Key.A), services.Switcher.Commands.Single(x => x.Name == "Speakers").Hotkey);
    }

    [Fact]
    public async Task RepeatedPageLoadsDoNotDuplicateCommands()
    {
        var services = new TestServices();
        using var page = services.CreatePage();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        Assert.Single(page.Commands);
        Assert.True(page.CanExecute());
    }

    [Fact]
    public async Task RecordingDefaultEventsDoNotClearPlaybackDefaults()
    {
        var services = new TestServices();
        var events = new AudioEvents();
        using var page = services.CreatePage(events);
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        var device = new AudioDeviceViewModel { Id = "A", FullName = "Headset", IsDefault = true };
        page.Devices.Add(device);
        events.Raise(new DefaultAudioDeviceChanged(AudioDeviceRoleType.Default, "Mic", AudioDeviceClass.Capture));
        Assert.True(device.IsDefault);
    }
}
