namespace AudioFlip;

internal static class CommandClipboard
{
    public static async Task CopyAsync(IClipboard clipboard, IO io, string command, object? feedback)
    {
        // The invoking button supplies its own completion callback via ICommand.CommandParameter.
        var report = feedback as Action<bool>;
        if (string.IsNullOrEmpty(command))
        {
            report?.Invoke(false);
            await io.ShowErrorAsync("Please select one or more devices.");
            return;
        }

        try
        {
            clipboard.SetTextContent(command);
        }
        catch (Exception e)
        {
            report?.Invoke(false);
            await io.ShowErrorAsync($"Could not copy the command to the clipboard.\n{e.Message}");
            return;
        }

        report?.Invoke(true);
    }
}
