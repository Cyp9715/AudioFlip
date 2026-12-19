namespace AudioFlip;

// A communication-device failure can leave the requested default in effect.
public sealed record SwitchResult(bool DefaultApplied, string? Error = null);
