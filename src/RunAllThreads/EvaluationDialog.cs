using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using dnSpy.Contracts.Debugger.CallStack;
using dnSpy.Contracts.Debugger.Evaluation;
using Microsoft.Win32;

namespace RunAllThreads;

internal sealed class EvaluationDialog : Window
{
    private readonly EvaluationService service;
    private readonly DbgStackFrame frame;
    private readonly DbgLanguage language;
    private readonly TextBox expression = new() { TabIndex = 0 };
    private readonly TextBox result = new()
    {
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        TabIndex = 2
    };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button evaluate = new() { Content = "_Evaluate", IsDefault = true, TabIndex = 1 };
    private readonly Button copy = new() { Content = "Copy _hex", TabIndex = 3 };
    private readonly Button save = new() { Content = "_Save bytes…", TabIndex = 4 };
    private readonly Button close = new() { Content = "_Close", IsCancel = true, TabIndex = 5 };
    private EvaluationResult? completed;
    private bool busy;

    public EvaluationDialog(EvaluationService service, DbgStackFrame frame, int frameIndex, DbgLanguage language)
    {
        this.service = service;
        this.frame = frame;
        this.language = language;
        Title = "Evaluate with All Threads";
        Width = 620;
        Height = 360;
        MinWidth = 470;
        MinHeight = 310;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var layout = new DockPanel { Margin = new Thickness(16) };
        var thread = frame.Thread.ManagedId is { } managedId
            ? $"Managed thread {managedId} (OS {frame.Thread.Id})"
            : $"OS thread {frame.Thread.Id}";
        AddDocked(layout, new TextBlock
        {
            Text = $"{frame.Process.Name} (PID {frame.Process.Id}) · {thread}",
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.SemiBold
        }, Dock.Top);
        AddDocked(layout, new TextBlock
        {
            Text = $"Frame {frameIndex} · {EvaluationService.DescribeFrame(frame, language)}",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 8)
        }, Dock.Top);
        AddDocked(layout, new TextBlock
        {
            Text = "Other threads in this process may run during evaluation.",
            TextWrapping = TextWrapping.Wrap
        }, Dock.Top);
        AddDocked(layout, new Label { Content = $"_Expression ({language.DisplayName})", Target = expression }, Dock.Top);
        AddDocked(layout, expression, Dock.Top);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        foreach (var button in new[] { evaluate, copy, save, close })
        {
            button.MinWidth = 90;
            button.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(button);
        }

        AddDocked(layout, buttons, Dock.Bottom);
        AddDocked(layout, new Label { Content = "_Result", Target = result }, Dock.Top);
        AddDocked(layout, status, Dock.Top);
        layout.Children.Add(result);
        Content = layout;

        expression.TextChanged += (_, _) => UpdateControls();
        evaluate.Click += EvaluateClicked;
        copy.Click += (_, _) => CopyHex();
        save.Click += SaveClicked;
        Loaded += (_, _) => expression.Focus();
        UpdateControls();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (busy)
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        completed?.Dispose();
        base.OnClosed(e);
    }

    private static void AddDocked(DockPanel panel, UIElement element, Dock dock)
    {
        DockPanel.SetDock(element, dock);
        panel.Children.Add(element);
    }

    private void UpdateControls()
    {
        var bytes = completed?.Bytes;
        evaluate.IsEnabled = !busy && !string.IsNullOrWhiteSpace(expression.Text);
        expression.IsReadOnly = busy;
        close.IsEnabled = !busy;
        copy.Visibility = save.Visibility = bytes == null ? Visibility.Collapsed : Visibility.Visible;
        copy.IsEnabled = !busy && bytes?.Length > 0;
        save.IsEnabled = !busy && bytes != null;
        copy.Content = bytes?.PreviewIsTruncated == true ? "Copy preview _hex" : "Copy _hex";
    }

    private async void EvaluateClicked(object sender, RoutedEventArgs e)
    {
        var text = expression.Text.Trim();
        if (busy || text.Length == 0)
            return;

        completed?.Dispose();
        completed = null;
        busy = true;
        UpdateControls();
        status.Text = "Evaluating…";
        result.Clear();
        try
        {
            completed = await Task.Run(() => service.Evaluate(frame, language, text));
            ShowStatus();
            result.Text = completed.DisplayValue;
        }
        catch (Exception exception)
        {
            status.Text = "Debugger error";
            result.Text = exception.Message;
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }

    private void ShowStatus(string? action = null)
    {
        if (completed is not { } evaluation)
            return;

        var label = evaluation.Status switch
        {
            EvaluationStatus.Returned => "Returned value",
            EvaluationStatus.Threw => "Expression threw",
            EvaluationStatus.DebuggerTimedOut => "Debugger timed out",
            EvaluationStatus.StaleFrame => "Stale frame",
            EvaluationStatus.Busy => "Debugger busy",
            EvaluationStatus.InvalidRequest => "Evaluation unavailable",
            _ => "Debugger error"
        };
        var state = evaluation.FinalProcessState.ToString().ToLowerInvariant();
        status.Text = $"{label} · {evaluation.Elapsed.TotalMilliseconds:N0} ms · Process {state}";
        if (action != null)
            status.Text += $" · {action}";
    }

    private void CopyHex()
    {
        if (busy || completed?.Bytes is not { Length: > 0 } bytes)
            return;

        try
        {
            Clipboard.SetText(bytes.PreviewHex);
            ShowStatus(bytes.PreviewIsTruncated ? "Copied preview hex" : "Copied hex");
        }
        catch (System.Runtime.InteropServices.ExternalException exception)
        {
            ShowStatus($"Copy failed. {exception.Message}");
        }
    }

    private async void SaveClicked(object sender, RoutedEventArgs e)
    {
        if (busy || completed?.Bytes is not { } bytes)
            return;

        var destination = new SaveFileDialog
        {
            Title = "Save bytes",
            FileName = "result.bin",
            DefaultExt = ".bin",
            Filter = "Binary file (*.bin)|*.bin|All files (*.*)|*.*"
        };
        if (destination.ShowDialog(this) != true)
            return;

        busy = true;
        UpdateControls();
        try
        {
            var path = destination.FileName;
            await Task.Run(() => bytes.Save(path));
            ShowStatus($"Saved {bytes.Length:N0} bytes");
        }
        catch (Exception exception)
        {
            ShowStatus($"Save failed. {exception.Message}");
        }
        finally
        {
            busy = false;
            UpdateControls();
        }
    }
}
