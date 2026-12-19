// Copyright (c) 2021 Jose Torres. All rights reserved. Licensed under the Apache License, Version 2.0. See LICENSE.md file in the project root for full license information.

namespace AudioFlip;

using MvvmGen;
using Windows.Devices.Enumeration;

[ViewModel]
public sealed partial class AudioDeviceViewModel
{
    [Property] private string _id;
    [Property] private string _fullName;
    [Property] private DeviceThumbnail? _img;
    [Property] private bool _isDefault;
    [Property] private bool _isDefaultCommunication;
    [Property] private bool _isEnabled;

    [PropertyInvalidate(nameof(IsEnabled))]
    public bool IsDisabled => !IsEnabled;

    [PropertyInvalidate(nameof(FullName))]
    public string Name
    {
        get
        {
            var start = FindDeviceSuffix();
            return start < 0 ? FullName : FullName[..start].TrimEnd();
        }
    }

    public bool IsSelected { get; set; } = true;

    [PropertyInvalidate(nameof(FullName))]
    public string DeviceName
    {
        get
        {
            var start = FindDeviceSuffix();
            return start < 0 ? string.Empty : FullName[(start + 1)..^1];
        }
    }

    [PropertyInvalidate(nameof(FullName))]
    public bool HasDeviceName => FindDeviceSuffix() >= 0;

    public static AudioDeviceViewModel Create(IAudioManager audioManager, AudioDevice deviceInfo, AudioDeviceClass deviceClass)
    {
        return new AudioDeviceViewModel
        {
            FullName = deviceInfo.Name,
            Id = deviceInfo.Id,
            IsEnabled = audioManager.IsActive(deviceInfo.Id),
            IsDefault = audioManager.IsDefault(deviceInfo.Id, deviceClass, AudioDeviceRoleType.Default),
            IsDefaultCommunication = audioManager.IsDefault(deviceInfo.Id, deviceClass, AudioDeviceRoleType.Communications),
        };
    }

    public void ReleaseThumbnail()
    {
        // WinUI can still realize an outgoing list item during a page transition.
        var thumbnail = Img;
        Img = null;
        thumbnail?.Dispose();
    }

    public void Update(AudioDeviceChanges changes)
    {
        if (changes.FullName != null)
            FullName = changes.FullName;

        if (changes.IsEnabled.HasValue)
            IsEnabled = changes.IsEnabled.Value;
    }

    private int FindDeviceSuffix()
    {
        // Localized names can omit the space before the adapter, e.g. 스피커(Realtek(R) Audio).
        if (string.IsNullOrEmpty(FullName) || !FullName.EndsWith(')'))
            return -1;

        var depth = 1;
        for (var i = FullName.Length - 2; i > 0; i--)
        {
            if (FullName[i] == ')')
                depth++;
            else if (FullName[i] == '(' && --depth == 0)
                return i < FullName.Length - 2 && !FullName.AsSpan(0, i).IsWhiteSpace() ? i : -1;
        }

        return -1;
    }
}
