// Copyright (c) 2021 Jose Torres. All rights reserved. Licensed under the Apache License, Version 2.0. See LICENSE.md file in the project root for full license information.

namespace AudioFlip;

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.InteropServices.WindowsRuntime;
using MvvmGen;
using Windows.Devices.Enumeration;

[ViewModel(GenerateConstructor = false)]
public sealed partial class AudioPageViewModel : IDisposable
{
    private readonly AudioEvents _events;
    private readonly AudioDeviceWatcher _audioDeviceWatcher;
    private readonly IO io;
    private readonly IAudioManager _audioManager;
    private readonly INotificationService _notificationService;
    private readonly IDispatcher _dispatcher;
    private readonly IClipboard _clipboard;
    private readonly IApp _app;
    private readonly AudioSwitcher _audioSwitcher;
    private AudioDeviceClass _deviceClass = AudioDeviceClass.Render;
    [Property] private ObservableCollection<AudioDeviceViewModel> _devices = new();
    [Property] private ObservableCollection<AudioDeviceViewModel> _filteredDevices = new();
    [Property] private ObservableCollection<AudioCommandViewModel> _commands = new();
    [Property] private string _command = string.Empty;
    [Property] private AudioCommandViewModel _selectedCommand = new();
    [Property] private Hotkey _hotkey = new();
    [Property] private int _hotkeySelectionStart;
    [Property] private int _isExecuting = 1;
    private IList<object> _selectedDevices = new List<object>();
    private bool initialized;
    private bool disposed;

    public AudioPageViewModel(
        AudioSwitcher audioSwitcher,
        AudioEvents events,
        AudioDeviceWatcher watcher,
        IAudioManager audioManager,
        INotificationService notificationService,
        IO iO,
        IDispatcher dispatcherQueue,
        IClipboard clipboard,
        IApp app)
    {
        _audioSwitcher = audioSwitcher;
        _dispatcher = dispatcherQueue;
        _clipboard = clipboard;
        _app = app;
        _audioManager = audioManager;
        _notificationService = notificationService;
        _audioDeviceWatcher = watcher;
        _events = events;
        io = iO;
    }

    private IEnumerable<AudioDeviceViewModel> SelectedDevices => _selectedDevices.Cast<AudioDeviceViewModel>();

    public async Task InitializeAsync(AudioDeviceClass deviceClass, bool watch = true, IList<object>? selectedDevices = null)
    {
        if (initialized || disposed)
            return;
        initialized = true;
        _deviceClass = deviceClass;
        _events.Events += AudioDeviceWatcher_Events;
        _devices.CollectionChanged += Devices_CollectionChanged;
        if (selectedDevices != null)
            _selectedDevices = selectedDevices;

        try
        {
            await _audioSwitcher.LoadAsync();
            if (disposed)
                return;

            foreach (var command in _audioSwitcher.Commands
                .Where(x => x.DeviceClass == deviceClass)
                .Select(x => ToViewModel(x)))
            {
                Commands.Add(command);
            }

            SelectedCommand = Commands.First();
            if (watch)
                await StartAudioWatcherAsync();
            if (!disposed)
                await LoadCommandAsync(SelectedCommand);
        }
        catch (OperationCanceledException) when (disposed)
        {
        }
        finally
        {
            --IsExecuting;
        }
    }

    public Task StartAudioWatcherAsync() =>
        _audioDeviceWatcher.StartAsync(_deviceClass);

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        _events.Events -= AudioDeviceWatcher_Events;
        _devices.CollectionChanged -= Devices_CollectionChanged;
        _audioDeviceWatcher.Stop();
        _selectedDevices = new List<object>();
        foreach (var device in Devices)
            device.ReleaseThumbnail();
    }

    public void SaveSelectedCommand()
    {
        if (!CanExecute())
            return;
        var command = SelectedCommand;
        command.DeviceIds = DeviceReference.UpdateSelection(
            command.DeviceIds,
            GetAvailableDevices(),
            SelectedDevices.Select(x => new AudioDevice(x.Id, x.FullName)));
        _audioSwitcher.SaveCommand(ToModel(command));
    }

    [Command(CanExecuteMethod = nameof(CanExecute))]
    public async Task ToggleAsync()
    {
        try
        {
            await _audioSwitcher.ToggleAsync(_deviceClass, SelectedCommand.DeviceIds, _notificationService);
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    [Command(CanExecuteMethod = nameof(CanExecute))]
    public async Task NewAsync()
    {
        try
        {
            var name = await io.GetMessageAsync("Please enter a name");
            if (name == null)
                return;

            var cmd = _audioSwitcher.AddCommand(name.Trim(), _deviceClass);
            var command = new AudioCommandViewModel { Name = cmd.Name };
            Commands.Add(command);
            SelectedCommand = command;
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    [Command(CanExecuteMethod = nameof(CanExecute))]
    public async Task RenameAsync()
    {
        try
        {
            var command = SelectedCommand;
            if (command == null)
                return;

            var newName = await io.GetMessageAsync("Please enter a new name", command.Name);
            if (newName == null)
                return;

            newName = newName.Trim();
            _audioSwitcher.RenameCommand(command.Name, newName, _deviceClass);
            command.Name = newName;
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    [Command(CanExecuteMethod = nameof(CanExecute))]
    public async Task DeleteAsync()
    {
        try
        {
            var command = SelectedCommand;
            if (command == null)
                return;

            _audioSwitcher.DeleteCommand(command.Name, _deviceClass);
            var i = Commands.IndexOf(command);
            if (i != -1)
            {
                SelectedCommand = i + 1 < Commands.Count ? Commands[i + 1] : Commands[i - 1];
                Commands.RemoveAt(i);
            }
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    [Command(CanExecuteMethod = nameof(CanExecute))]
    public async Task CopyCommandToClipboardAsync()
    {
        var cmd = GetCmd();
        if (cmd.Length == 0)
        {
            await io.ShowErrorAsync("Please select one or more devices.");
            return;
        }

        _clipboard.SetTextContent(cmd);

        var message = $"The following command has been copied to your clipboard:\n\n{cmd}\n\n" +
            "This command can be executed from the command line or using your favorite software to run it.\n";
        await io.ShowMessageAsync("Success", message);
    }

    public async Task ToggleDeviceVisibilityAsync(AudioDeviceViewModel device, bool sync = false)
    {
        try
        {
            var isDisabled = !_audioManager.IsDisabled(device.Id);
            var isEnabled = !isDisabled;
            _audioManager.SetVisibility(device.Id, isEnabled);
            if (sync)
                device.IsEnabled = isEnabled;
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    public async Task SetAsDefaultAsync(string id, AudioDeviceRoleType role)
    {
        if (!_audioManager.SetDefaultDevice(id, role))
        {
            var target = role == AudioDeviceRoleType.Default ? "default device" : "communication device";
            await io.ShowErrorAsync($"The {target} could not be changed. Check that the device is connected and enabled.");
        }
    }

    public Command ToModel(AudioCommandViewModel cmd)
    {
        return new(cmd.Name, _deviceClass)
        {
            Action = CommandType.Set,
            Hotkey = cmd.Hotkey,
            Devices = cmd.DeviceIds,
        };
    }

    public AudioCommandViewModel ToViewModel(Command command)
    {
        return new()
        {
            Name = command.Name,
            Hotkey = command.Hotkey,
            DeviceIds = command.Devices,
        };
    }

    public async Task TrySetHotkeyAsync(Hotkey hotkey, bool persist = true)
    {
        try
        {
            SetHotkey(hotkey, persist);
        }
        catch (Exception e)
        {
            await io.ShowErrorAsync(e.Message);
        }
    }

    public void SetHotkey(Hotkey hotkey, bool persist = true)
    {
        if (persist && !CanExecute())
            return;
        if (!hotkey.Modifiers.HasFlag(KeyModifiers.Control)
            && !hotkey.Modifiers.HasFlag(KeyModifiers.Menu))
        {
            hotkey = Hotkey.Empty;
        }

        if (persist)
        {
            var command = ToModel(SelectedCommand);
            _audioSwitcher.ChangeCommandHotkey(command, hotkey);
        }

        SelectedCommand.Hotkey = Hotkey = hotkey;
    }

    public IEnumerable<(string Name, Action Action, bool IsChecked, bool IsEnabled)> GetDeviceMenuOptions(AudioDeviceViewModel? device)
    {
        if (device != null)
        {
            yield return (_audioManager.IsDisabled(device.Id) ? "Enable" : "Disable", async () => await ToggleDeviceVisibilityAsync(device), false, true);
            yield return ("Set as Default Device", async () => await SetAsDefaultAsync(device.Id, AudioDeviceRoleType.Default), false, device.IsEnabled && !device.IsDefault);
            yield return ("Set as Default Communication Device", async () => await SetAsDefaultAsync(device.Id, AudioDeviceRoleType.Communications), false, device.IsEnabled && !device.IsDefaultCommunication);
            yield return (string.Empty, () => { }, false, true);
        }

        yield return ("Show Disabled Devices", ToggleShowDisabledDevices, _audioSwitcher.ShowDisabledDevices, true);
    }

    public void ToggleShowDisabledDevices()
    {
        _audioSwitcher.SetShowDisabledDevices(!_audioSwitcher.ShowDisabledDevices);
        using var executing = new ExecutingBlock(this);
        UpdateFilteredDevices();
    }

    public string GetCmd() => CLI.BuildCommand(_deviceClass, GetCommandDevices());

    public string GetCmdArgs() => CLI.BuildCommandArgs(_deviceClass, GetCommandDevices());

    public async void CommandSelectionChanged()
    {
        using var executing = new ExecutingBlock(this);
        await LoadCommandAsync(SelectedCommand);
    }

    public async Task LoadCommandAsync(AudioCommandViewModel command)
    {
        using var executing = new ExecutingBlock(this);
        UpdateFilteredDevices();
        SelectDevices(Devices.Where(x => IsDeviceSelected(command, x)));
        await TrySetHotkeyAsync(command.Hotkey, false);
        Command = GetCmd();
    }

    public void DeviceSelectionChanged()
    {
        if (!CanExecute())
            return;

        SaveSelectedCommand();
        Command = GetCmd();
        UpdateFilteredDevices();
    }

    public void SelectDevices(IEnumerable<AudioDeviceViewModel> devices)
    {
        var selection = devices.Distinct().ToArray();
        _selectedDevices.Clear();

        foreach (var device in selection)
            _selectedDevices.Add(device);
    }

    [CommandInvalidate(nameof(IsExecuting))]
    public bool CanExecute()
    {
        return !disposed && IsExecuting == 0;
    }

    private void Devices_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        using var executing = new ExecutingBlock(this);
        UpdateFilteredDevices();
        SelectDevices(Devices.Where(x => IsDeviceSelected(SelectedCommand, x)));
        Command = GetCmd();
    }

    private void UpdateFilteredDevices()
    {
        FilteredDevices.Remove(d => !Devices.Any(e => e.Id == d.Id));

        var orderedDevices = Devices.Where(x => Valid(x)).OrderByDescending(x => x.IsEnabled).ToArray();

        foreach (var device in Devices)
        {
            if (Valid(device))
            {
                var index = Math.Clamp(Array.IndexOf(orderedDevices, device), 0, FilteredDevices.Count);
                if (!FilteredDevices.Contains(device))
                    FilteredDevices.Insert(index, device);
            }
            else
            {
                if (FilteredDevices.Contains(device))
                    FilteredDevices.Remove(device);
            }
        }

        return;

        bool Valid(AudioDeviceViewModel model)
        {
            return _audioSwitcher.ShowDisabledDevices || model.IsEnabled || IsDeviceSelected(SelectedCommand, model);
        }
    }

    private AudioDevice[] GetAvailableDevices() => Devices.Select(x => new AudioDevice(x.Id, x.FullName)).ToArray();

    private AudioDevice[] GetCommandDevices()
    {
        // ListView.SelectedItems follows enumeration order after a refresh.
        // Resolve against all devices, but emit only available ones in saved order.
        var available = GetAvailableDevices();
        var remaining = available.ToDictionary(x => x.Id);
        var ordered = new List<AudioDevice>();
        foreach (var reference in SelectedCommand.DeviceIds)
        {
            if (DeviceReference.TryResolveId(reference, available, out var id) && remaining.Remove(id, out var device))
                ordered.Add(device);
        }

        return ordered.ToArray();
    }

    private bool IsDeviceSelected(AudioCommandViewModel command, AudioDeviceViewModel device)
    {
        return command.DeviceIds.Any(reference => DeviceReference.IsMatch(reference, new(device.Id, device.FullName), GetAvailableDevices()));
    }

    private void AudioDeviceWatcher_Events(object @event)
    {
        async void Handler()
        {
            if (disposed)
                return;
            try
            {
                using var executing = new ExecutingBlock(this);
                switch (@event)
                {
                    case DefaultAudioDeviceChanged defaultDeviceChanged when defaultDeviceChanged.DeviceClass == _deviceClass:
                        OnEvent(defaultDeviceChanged);
                        break;
                    case AudioDeviceAdded deviceAdded:
                        await OnEvent(deviceAdded);
                        break;
                    case AudioDeviceUpdated deviceUpdated:
                        OnEvent(deviceUpdated);
                        break;
                    case AudioDeviceRemoved deviceRemoved:
                        OnEvent(deviceRemoved);
                        break;
                }
            }
            catch (Exception e)
            {
                await _notificationService.ShowNotificationAsync(e.Message);
            }
        }

        _dispatcher.Enqueue(Handler);
    }

    private void OnEvent(DefaultAudioDeviceChanged e)
    {
        foreach (var deviceVm in Devices)
        {
            var role = e.Role;

            if (role == AudioDeviceRoleType.Default)
                deviceVm.IsDefault = e.Id == deviceVm.Id;
            else if (role == AudioDeviceRoleType.Communications)
                deviceVm.IsDefaultCommunication = e.Id == deviceVm.Id;
        }
    }

    private async Task OnEvent(AudioDeviceAdded e)
    {
        var device = e.Device;
        if (Devices.Any(x => x.Id == device.Id))
            return;

        var deviceVm = AudioDeviceViewModel.Create(_audioManager, device, _deviceClass);
        Devices.Add(deviceVm);
        try
        {
            var deviceInfo = await DeviceInformation.CreateFromIdAsync(device.Id);
            var thumbnail = await deviceInfo.GetThumbnailAsync();
            if (disposed || !Devices.Contains(deviceVm))
                thumbnail.Dispose();
            else
                deviceVm.Img = thumbnail;
        }
        catch
        {
        }
    }

    private void OnEvent(AudioDeviceUpdated e)
    {
        var changes = e.Changes;
        var deviceVm = Devices.FirstOrDefault(x => x.Id == e.Id);
        if (deviceVm != null)
        {
            deviceVm.Update(changes);
            UpdateFilteredDevices();
            SelectDevices(Devices.Where(x => IsDeviceSelected(SelectedCommand, x)));
            Command = GetCmd();
        }
    }

    private void OnEvent(AudioDeviceRemoved deviceRemoved)
    {
        foreach (var device in Devices.Where(x => x.Id == deviceRemoved.Id))
            device.ReleaseThumbnail();
        Devices.Remove(x => x.Id == deviceRemoved.Id);
    }

    public sealed class ExecutingBlock : IDisposable
    {
        private readonly AudioPageViewModel model;

        public ExecutingBlock(AudioPageViewModel model)
        {
            this.model = model;
            ++model.IsExecuting;
        }

        public void Dispose()
        {
            --model.IsExecuting;
        }
    }
}
