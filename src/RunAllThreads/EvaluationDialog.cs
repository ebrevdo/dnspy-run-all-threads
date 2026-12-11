using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using dnSpy.Contracts.Debugger.CallStack;
using dnSpy.Contracts.Debugger.Evaluation;
using dnSpy.Contracts.Debugger.Text;

namespace RunAllThreads;

internal sealed class EvaluationDialog : Window
{
    private readonly DbgStackFrame frame;
    private readonly DbgLanguage language;
    private readonly TextBox expression = new();
    private readonly TextBox result = new()
    {
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly Button evaluate = new() { Content = "_Evaluate", IsDefault = true, IsEnabled = false };
    private readonly Button close = new() { Content = "_Close", IsCancel = true };
    private bool evaluating;

    public EvaluationDialog(DbgStackFrame frame, DbgLanguage language)
    {
        this.frame = frame;
        this.language = language;
        Title = "Evaluate with All Threads";
        Width = 560;
        Height = 280;
        MinWidth = 400;
        MinHeight = 250;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var layout = new DockPanel { Margin = new Thickness(16) };
        AddDocked(layout, new TextBlock
        {
            Text = "Other threads in this process may run during evaluation.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        }, Dock.Top);
        AddDocked(layout, new Label { Content = $"_Expression ({language.DisplayName})", Target = expression }, Dock.Top);
        AddDocked(layout, expression, Dock.Top);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        evaluate.MinWidth = close.MinWidth = 90;
        evaluate.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(evaluate);
        buttons.Children.Add(close);
        AddDocked(layout, buttons, Dock.Bottom);
        AddDocked(layout, new Label { Content = "_Result", Target = result }, Dock.Top);
        layout.Children.Add(result);
        Content = layout;

        expression.TextChanged += (_, _) => UpdateControls();
        evaluate.Click += EvaluateClicked;
        Loaded += (_, _) => expression.Focus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (evaluating)
            e.Cancel = true;
        base.OnClosing(e);
    }

    private static void AddDocked(DockPanel panel, UIElement element, Dock dock)
    {
        DockPanel.SetDock(element, dock);
        panel.Children.Add(element);
    }

    private void UpdateControls()
    {
        evaluate.IsEnabled = !evaluating && !string.IsNullOrWhiteSpace(expression.Text);
        expression.IsReadOnly = evaluating;
        close.IsEnabled = !evaluating;
    }

    private async void EvaluateClicked(object sender, RoutedEventArgs e)
    {
        var text = expression.Text.Trim();
        if (evaluating || text.Length == 0)
            return;

        evaluating = true;
        UpdateControls();
        result.Text = "Evaluating…";
        try
        {
            result.Text = await Task.Run(() => EvaluateExpression(text));
        }
        catch (Exception exception)
        {
            result.Text = $"Evaluation failed. {exception.Message}";
        }
        finally
        {
            evaluating = false;
            UpdateControls();
        }
    }

    private string EvaluateExpression(string text)
    {
        if (frame.IsClosed || frame.Runtime.Process.IsRunning)
            return "The selected stack frame is no longer paused. Reopen the command at a breakpoint.";

        var context = language.CreateContext(frame, DbgEvaluationContextOptions.RunAllThreads,
            funcEvalTimeout: TimeSpan.FromSeconds(3));
        try
        {
            var info = new DbgEvaluationInfo(context, frame);
            var evaluation = language.ExpressionEvaluator.Evaluate(info, text, DbgEvaluationOptions.Expression, state: null);
            if (evaluation.Value is not { } value)
                return evaluation.Error ?? "The expression returned no value.";

            try
            {
                var writer = new DbgStringBuilderTextWriter();
                const DbgValueFormatterOptions formatOptions = DbgValueFormatterOptions.Decimal |
                    DbgValueFormatterOptions.NoDebuggerDisplay | DbgValueFormatterOptions.IntrinsicTypeKeywords;
                language.Formatter.FormatValue(info, writer, value, formatOptions, CultureInfo.CurrentCulture);
                return evaluation.IsThrownException ? $"Expression threw {writer.Text}" : writer.Text;
            }
            finally
            {
                value.Close();
            }
        }
        finally
        {
            context.Close();
        }
    }
}
