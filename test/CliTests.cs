namespace AudioFlip.Tests;

public sealed class CliTests
{
    [Theory]
    [InlineData("-recording", "Mic")]
    [InlineData("Mic", "-recording")]
    public void RecordingFlagWorksInEitherPosition(string first, string second)
    {
        CLI.ParseArguments([first, second], out var devices, out var type);
        Assert.Equal(AudioDeviceClass.Capture, type);
        Assert.Equal(new[] { "Mic" }, devices);
    }

    [Fact]
    public void ContradictoryDeviceClassesAreRejected()
    {
        Assert.Throws<CLIException>(() => CLI.ParseArguments(["-recording", "Mic", "-playback"], out _, out _));
    }

    [Fact]
    public void WhitespaceIsNotPartOfUnquotedArguments()
    {
        Assert.Equal(new[] { "Mic", "-recording" }, CLI.ParseArguments("  \tMic   -recording  "));
    }

    [Theory]
    [InlineData("USB Microphone")]
    [InlineData("마이크 | USB")]
    [InlineData("Microphone \"Studio\" \\ Interface")]
    [InlineData("Microphone\\")]
    public void GeneratedCommandsRoundTripNames(string name)
    {
        var device = new AudioDevice("A", name);
        var args = CLI.ParseArguments(CLI.BuildCommandArgs(AudioDeviceClass.Capture, [device]));
        CLI.ParseArguments(args, out var devices, out var type);
        Assert.Equal(AudioDeviceClass.Capture, type);
        Assert.Equal("A", CLI.GetDeviceId(Assert.Single(devices), [device]));
    }

    [Fact]
    public void CopiedEndpointTakesPriorityOverAnIdenticalLiteralName()
    {
        AudioDevice[] devices = [new("A", "Mic / id:Desk"), new("Desk", "Renamed")];
        Assert.Equal("Desk", CLI.GetDeviceId("Mic / id:Desk", devices));
    }

    [Theory]
    [InlineData("Mic / id:Desk")]
    [InlineData("Mic / id:Left")]
    [InlineData("Mic / id:")]
    public async Task EndpointMarkerInsideNameWorksForPlainAndCopiedCommands(string name)
    {
        var s = new TestServices();
        var mic = new AudioDevice("A", name);
        s.Audio.Devices = [new("B", "Mic"), mic];
        var cli = new CLI(s.Audio, s.Storage, new NoNotificationService());
        await cli.RunAsync([name, "-recording"]);
        Assert.Equal("A", s.Audio.Defaults[AudioDeviceRoleType.Default]);
        s.Audio.Defaults.Clear();
        await cli.RunAsync(CLI.BuildCommandArgs(AudioDeviceClass.Capture, [mic]));
        Assert.Equal("A", s.Audio.Defaults[AudioDeviceRoleType.Default]);
    }

    [Fact]
    public async Task AmbiguousLiteralNamesNeverFallBackToTheShorterName()
    {
        var s = new TestServices();
        s.Audio.Devices = [new("A", "Mic / id:Desk"), new("B", "Mic"), new("C", "Mic / id:Desk")];
        var cli = new CLI(s.Audio, s.Storage, new NoNotificationService());
        await Assert.ThrowsAsync<CLIException>(() => cli.RunAsync(["Mic / id:Desk", "-recording"]));
        Assert.Empty(s.Audio.Changes);
    }

    [Fact]
    public void CopiedEndpointSurvivesRenamesAndRejectsUnrelatedLegacyHashMatches()
    {
        var original = new AudioDevice("A0", "Headset");
        var args = CLI.ParseArguments(CLI.BuildCommandArgs(AudioDeviceClass.Render, [original]));
        var other = new AudioDevice("A1", "Monitor");
        Assert.Equal(original.Id.GetDjb2HashCode(), other.Id.GetDjb2HashCode());
        Assert.Throws<CLIException>(() => CLI.GetDeviceId(args[0], [other]));
        Assert.Equal("A0", CLI.GetDeviceId(args[0], [new("A0", "Renamed"), new("B", "Headset")]));
        Assert.Equal("B", CLI.GetDeviceId(args[0], [other, new("B", "Headset")]));
        Assert.Throws<CLIException>(() => CLI.GetDeviceId(args[0], [new("B", "Headset"), new("C", "Headset")]));
    }

    [Fact]
    public void EndpointAndLegacyNumbersCanDisambiguateIdenticalNames()
    {
        const string id = @"\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{a24b16c0-9ed0-4cbc-a649-2903f0ca29ea}#GUID";
        AudioDevice[] choices = [new("B", "USB / 1"), new(id, "USB / 1")];
        var argument = Assert.Single(CLI.ParseArguments(CLI.EncodeName(choices[1])));
        Assert.Equal(id, CLI.GetDeviceId(argument, choices));
        Assert.Equal(id, CLI.GetDeviceId($"USB / 1 / {id.GetDjb2HashCode()}", choices));
        Assert.Throws<CLIException>(() => CLI.GetDeviceId("USB / id:", choices));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task CliReportsUnavailableRejectedAndPartialSwitches(bool disabled, bool partial)
    {
        var s = new TestServices();
        s.Audio.Devices = [new("A", "Headset")];
        s.Audio.States["A"] = disabled ? AudioDeviceState.Disabled : AudioDeviceState.Active;
        s.Audio.FailDefaultChange = !disabled && !partial;
        s.Audio.FailCommunicationChange = partial;
        var cli = new CLI(s.Audio, s.Storage, new NoNotificationService());
        var error = await Assert.ThrowsAsync<CLIException>(() => cli.RunAsync(["Headset", "-playback"]));
        Assert.Contains("Headset", error.Message);
        Assert.Equal(partial, s.Audio.Defaults.ContainsKey(AudioDeviceRoleType.Default));
        Assert.False(s.Audio.Defaults.ContainsKey(AudioDeviceRoleType.Communications));
        if (disabled)
            Assert.Empty(s.Audio.Changes);
        if (partial)
            Assert.Contains("communication device", error.Message);
    }

    [Fact]
    public async Task CliUsesOneSnapshotAndSkipsDisabledDeviceWhenAnotherCanSwitch()
    {
        var s = new TestServices();
        s.Audio.Devices = [new("A", "Headset"), new("B", "Speakers")];
        s.Audio.States["A"] = AudioDeviceState.Disabled;
        await new CLI(s.Audio, s.Storage, new NoNotificationService()).RunAsync(["Headset", "Speakers"]);
        Assert.Equal(1, s.Audio.Enumerations);
        Assert.Equal("B", s.Audio.Defaults[AudioDeviceRoleType.Default]);
    }

    [Fact]
    public void UnterminatedQuotesAreRejected()
    {
        Assert.Throws<CLIException>(() => CLI.ParseArguments("\"Microphone"));
    }

    [Fact]
    public void OversizedHashIsRejected()
    {
        Assert.Throws<CLIException>(() => CLI.DecodeName("Microphone / 4294967296"));
    }
}
