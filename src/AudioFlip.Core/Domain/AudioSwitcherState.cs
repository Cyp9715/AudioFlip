// Copyright (c) 2021 Jose Torres. All rights reserved. Licensed under the Apache License, Version 2.0. See LICENSE.md file in the project root for full license information.

namespace AudioFlip;

using System.Text.Json.Serialization;

public sealed record AudioSwitcherState
{
    public static string ForkedRepository { get; } = "https://github.com/Cyp9715/AudioFlip";
    public static string Title { get; } = "AudioFlip";
    public static string Version { get; } = "1.2.3";

    // Missing lists must trigger recovery instead of silently loading as empty.
    [JsonRequired]
    public List<Command> Commands { get; set; } = new();
    public bool RunAtStartup { get; set; } = true;
    public bool RunAtStartupMinimized { get; set; } = true;
    public bool RunInBackground { get; set; } = true;
    public bool ShowDisabledDevices { get; set; } = false;
    public bool SwitchCommunicationDevice { get; set; } = true;
    public bool DarkTheme { get; set; } = true;

    public void EnsureDefaultCommands()
    {
        if (!Commands.Any(x => x.DeviceClass == AudioDeviceClass.Render))
            Commands.Add(new("Default command", AudioDeviceClass.Render));
        if (!Commands.Any(x => x.DeviceClass == AudioDeviceClass.Capture))
            Commands.Add(new("Default recording command", AudioDeviceClass.Capture));
    }
}
