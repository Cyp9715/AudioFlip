// Copyright (c) 2021 Jose Torres. All rights reserved. Licensed under the Apache License, Version 2.0. See LICENSE.md file in the project root for full license information.

namespace AudioFlip.Core.Application;

public sealed class AudioSwitcherToggler
{
    private readonly IAudioManager audioManager;
    private readonly INotificationService notificationService;

    public AudioSwitcherToggler(IAudioManager audioManager, INotificationService notificationService)
    {
        this.audioManager = audioManager;
        this.notificationService = notificationService;
    }

    public async Task<SwitchResult> ToggleAsync(
        AudioDeviceClass deviceClass,
        IEnumerable<string> devices,
        bool switchCommunicationDevice,
        AudioDevice[]? availableDevices = null)
    {
        var targets = devices.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (targets.Length == 0)
        {
            // An empty command must not prevent the other half of a shared hotkey.
            var category = deviceClass == AudioDeviceClass.Render ? "playback" : "recording";
            return await ReportFailureAsync($"Please select one or more {category} devices.");
        }

        availableDevices ??= await audioManager.GetAllDevicesAsync(deviceClass);
        var resolvedDeviceIds = targets
            .Select(device => DeviceReference.TryResolveId(device, availableDevices, out var id) ? id : device)
            .Distinct()
            .ToArray();

        var skipped = new List<string>();
        var defaultAudioDevice = audioManager.GetDefaultAudioId(deviceClass, AudioDeviceRoleType.Default);

        foreach (var deviceId in GetNext(resolvedDeviceIds, defaultAudioDevice))
        {
            var device = availableDevices.FirstOrDefault(x => x.Id == deviceId);
            var deviceName = device?.Name ?? DeviceReference.GetSavedName(deviceId) ?? deviceId;

            if (device == null)
            {
                skipped.Add($"Skipped '{deviceName}' because it is unavailable.");
                continue;
            }

            var deviceState = audioManager.GetState(deviceId);
            if (!deviceState.HasFlag(AudioDeviceState.Active))
            {
                skipped.Add($"Skipped '{deviceName}' because it is {deviceState.ToString().ToLowerInvariant()}.");
                continue;
            }

            if (!audioManager.SetDefaultDevice(deviceId, AudioDeviceRoleType.Default))
            {
                skipped.Add($"Could not set '{deviceName}' as the default device.");
                continue;
            }

            if (audioManager.GetDefaultAudioId(deviceClass, AudioDeviceRoleType.Default) != deviceId)
            {
                skipped.Add($"Skipped '{deviceName}' because it may be disconnected.");
                continue;
            }

            if (switchCommunicationDevice && !audioManager.SetDefaultDevice(deviceId, AudioDeviceRoleType.Communications))
            {
                return await ReportFailureAsync(
                    $"The default device is '{deviceName}', but the communication device could not be changed.",
                    defaultApplied: true);
            }

            if (deviceId == defaultAudioDevice && skipped.Count > 0)
                await notificationService.ShowNotificationAsync($"⚠️ {string.Join(Environment.NewLine, skipped)}");
            else
                await notificationService.ShowNotificationAsync($"✔️ {deviceName}");

            return new SwitchResult(true);
        }

        return await ReportFailureAsync(string.Join(Environment.NewLine, skipped));
    }

    private async Task<SwitchResult> ReportFailureAsync(string error, bool defaultApplied = false)
    {
        await notificationService.ShowNotificationAsync($"⚠️ {error}");
        return new SwitchResult(defaultApplied, error);
    }

    private static IEnumerable<string> GetNext(string[] devices, string currentDeviceId)
    {
        for (int i = 0; i < devices.Length; ++i)
        {
            var device = devices[i];
            if (device == currentDeviceId)
                return devices.Skip(i + 1).Concat(devices.Take(i + 1));
        }

        return devices;
    }
}
