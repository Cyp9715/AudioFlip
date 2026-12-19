namespace AudioFlip;

using System.Windows.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

public sealed partial class CommandBar : UserControl
{
    public static readonly DependencyProperty CommandTextProperty = DependencyProperty.Register(
        nameof(CommandText),
        typeof(string),
        typeof(CommandBar),
        new PropertyMetadata(string.Empty, (sender, _) => ((CommandBar)sender).ResetFeedback()));
    public static readonly DependencyProperty CopyCommandProperty = DependencyProperty.Register(nameof(CopyCommand), typeof(ICommand), typeof(CommandBar), null);
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(CommandBar), new PropertyMetadata(string.Empty));
    public static readonly DependencyProperty LabelCommandProperty = DependencyProperty.Register(nameof(LabelCommand), typeof(ICommand), typeof(CommandBar), null);

    private DispatcherQueueTimer? resetTimer;

    public CommandBar()
    {
        InitializeComponent();
        Loaded += (_, _) => CopyButton.CommandParameter = (Action<bool>)OnCopyResult;
        Unloaded += (_, _) =>
        {
            CopyButton.CommandParameter = null;
            ResetFeedback();
        };
    }

    public string CommandText
    {
        get => (string)GetValue(CommandTextProperty);
        set => SetValue(CommandTextProperty, value);
    }

    public ICommand CopyCommand
    {
        get => (ICommand)GetValue(CopyCommandProperty);
        set => SetValue(CopyCommandProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public ICommand LabelCommand
    {
        get => (ICommand)GetValue(LabelCommandProperty);
        set => SetValue(LabelCommandProperty, value);
    }

    public Visibility GetLabelVisibility(string label) => string.IsNullOrEmpty(label) ? Visibility.Collapsed : Visibility.Visible;

    private void OnCopyResult(bool succeeded)
    {
        ResetFeedback();
        if (!succeeded || !IsLoaded)
            return;

        CopyIcon.Symbol = Symbol.Accept;
        resetTimer = DispatcherQueue.CreateTimer();
        resetTimer.Interval = TimeSpan.FromMilliseconds(1500);
        resetTimer.IsRepeating = false;
        resetTimer.Tick += OnFeedbackElapsed;
        resetTimer.Start();

        FrameworkElementAutomationPeer.FromElement(CopyButton)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.MostRecent,
            "Command copied.",
            "AudioFlip.Copy");
    }

    private void OnFeedbackElapsed(DispatcherQueueTimer sender, object args)
    {
        if (sender == resetTimer)
            ResetFeedback();
    }

    private void ResetFeedback()
    {
        if (resetTimer == null)
            return;

        resetTimer.Stop();
        resetTimer.Tick -= OnFeedbackElapsed;
        resetTimer = null;
        CopyIcon.Symbol = Symbol.Copy;
    }
}
