namespace AudioFlip.Tests;

public sealed class AudioPageTests
{
    [Theory]
    [InlineData("스피커(Realtek(R) Audio)", "스피커", "Realtek(R) Audio")]
    [InlineData("Speakers (USB Audio)", "Speakers", "USB Audio")]
    [InlineData("Headset (Work) (USB)", "Headset (Work)", "USB")]
    [InlineData("Mic", "Mic", "")]
    [InlineData("Mic ()", "Mic ()", "")]
    [InlineData("Mic (USB) rear", "Mic (USB) rear", "")]
    public void DeviceLabelsPreserveTheOriginalCommandName(string fullName, string name, string adapter)
    {
        var device = new AudioDeviceViewModel { FullName = fullName };
        Assert.Equal(name, device.Name);
        Assert.Equal(adapter, device.DeviceName);
        Assert.Equal(adapter.Length > 0, device.HasDeviceName);
        Assert.Equal(fullName, device.FullName);
    }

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
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyPlaybackCommandReportsTheClipboardResultAndOnlyShowsErrors(bool failWrite)
    {
        var services = new TestServices(new Command("Desk", AudioDeviceClass.Render, devices: [DeviceReference.Encode("A", "Headset")]));
        services.Clipboard.FailWrite = failWrite;
        using var page = services.CreatePage();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        page.Devices.Add(new() { Id = "A", FullName = "Headset", IsEnabled = true });
        await page.LoadCommandAsync(page.SelectedCommand);
        var feedback = new List<bool>();

        await page.CopyCommandToClipboardAsync(new Action<bool>(feedback.Add));

        Assert.Equal(!failWrite, Assert.Single(feedback));
        if (failWrite)
        {
            Assert.Null(services.Clipboard.Text);
            Assert.Contains("Clipboard busy.", Assert.Single(services.IO.Messages));
        }
        else
        {
            Assert.Equal("AudioFlip \"Headset / id:A\" -playback", services.Clipboard.Text);
            Assert.Empty(services.IO.Messages);
        }
    }

    [Fact]
    public async Task CopyWithoutDevicesReportsAnErrorAndLeavesTheClipboardUntouched()
    {
        var services = new TestServices();
        services.Clipboard.SetTextContent("previous content");
        using var page = services.CreatePage();
        await page.InitializeAsync(AudioDeviceClass.Render, watch: false);
        var feedback = new List<bool>();

        await page.CopyCommandToClipboardAsync(new Action<bool>(feedback.Add));

        Assert.False(Assert.Single(feedback));
        Assert.Equal("previous content", services.Clipboard.Text);
        Assert.Contains("select one or more devices", Assert.Single(services.IO.Messages));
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
