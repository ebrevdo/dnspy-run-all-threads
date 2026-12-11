using System.ComponentModel.Composition;
using System.Windows.Controls;
using System.Windows.Input;
using dnSpy.Contracts.App;
using dnSpy.Contracts.Controls;
using dnSpy.Contracts.Debugger;
using dnSpy.Contracts.Debugger.CallStack;
using dnSpy.Contracts.Debugger.Evaluation;
using dnSpy.Contracts.Extension;
using dnSpy.Contracts.Menus;
using dnSpy.Contracts.MVVM;

namespace RunAllThreads;

[ExportExtension]
internal sealed class Extension : IExtension
{
    public ExtensionInfo ExtensionInfo { get; } = new()
    {
        ShortDescription = "Evaluate a debugger expression with the other debuggee threads running."
    };

    public IEnumerable<string> MergedResourceDictionaries => Array.Empty<string>();

    public void OnEvent(ExtensionEvent @event, object? obj)
    {
    }
}

[Export(typeof(EvaluationCommands))]
internal sealed class EvaluationCommands
{
    private readonly IAppWindow appWindow;
    private readonly DbgManager debugger;
    private readonly DbgLanguageService languages;
    private readonly DbgCallStackService callStack;
    private readonly EvaluationService evaluation;

    [ImportingConstructor]
    public EvaluationCommands(IAppWindow appWindow, DbgManager debugger, DbgCallStackService callStack,
        DbgLanguageService languages, EvaluationService evaluation)
    {
        this.appWindow = appWindow;
        this.debugger = debugger;
        this.callStack = callStack;
        this.languages = languages;
        this.evaluation = evaluation;
    }

    public DbgStackFrame? ActiveFrame => callStack.ActiveFrame;

    public string? UnavailableReason(DbgStackFrame? frame)
    {
        var process = frame?.Process ?? debugger.CurrentProcess.Current;
        if (process?.State == DbgProcessState.Running)
            return "process is running";

        var runtime = frame?.Runtime ?? debugger.CurrentRuntime.Current;
        if (runtime != null && !EvaluationService.IsSupported(runtime))
            return "unsupported runtime";

        return frame != null && frame.HasFunctionToken && EvaluationService.IsPaused(frame)
            ? null : "no paused managed frame selected";
    }

    public void Open(DbgStackFrame? frame)
    {
        if (frame == null || UnavailableReason(frame) != null)
            return;

        int index = callStack.Frames.Frames.IndexOf(frame);
        if (index < 0)
            return;

        var language = languages.GetCurrentLanguage(frame.Runtime.RuntimeKindGuid);
        var dialog = new EvaluationDialog(evaluation, frame, index, language) { Owner = appWindow.MainWindow };
        dialog.ShowDialog();
    }
}

[ExportMenuItem(OwnerGuid = MenuConstants.APP_MENU_DEBUG_GUID,
    Group = MenuConstants.GROUP_APP_MENU_DEBUG_CONTINUE, Order = 100,
    Header = EvaluateCommand.Title, InputGestureText = "Ctrl+Alt+J")]
internal sealed class EvaluateCommand : MenuItemBase
{
    public const string Title = "Evaluate with All Threads…";
    private readonly EvaluationCommands commands;

    [ImportingConstructor]
    public EvaluateCommand(EvaluationCommands commands) => this.commands = commands;

    public override bool IsEnabled(IMenuItemContext context) => commands.UnavailableReason(commands.ActiveFrame) == null;

    public override string? GetHeader(IMenuItemContext context)
    {
        var reason = commands.UnavailableReason(commands.ActiveFrame);
        return reason == null ? null : $"{Title} ({reason})";
    }

    public override void Execute(IMenuItemContext context) => commands.Open(commands.ActiveFrame);
}

[ExportAutoLoaded]
internal sealed class EvaluateShortcut : IAutoLoaded
{
    [ImportingConstructor]
    public EvaluateShortcut(IWpfCommandService wpfCommands, Lazy<EvaluationCommands> commands)
    {
        var command = new RelayCommand(_ => commands.Value.Open(commands.Value.ActiveFrame),
            _ => commands.Value.UnavailableReason(commands.Value.ActiveFrame) == null);
        wpfCommands.GetCommands(ControlConstants.GUID_MAINWINDOW).Add(command, ModifierKeys.Control | ModifierKeys.Alt, Key.J);
    }
}

[ExportMenuItem(Group = MenuConstants.GROUP_CTX_DBG_CALLSTACK_FRAME, Order = 25,
    Header = "Evaluate Once with All Threads…")]
internal sealed class EvaluateCallStackCommand : MenuItemBase
{
    private readonly EvaluationCommands commands;

    [ImportingConstructor]
    public EvaluateCallStackCommand(EvaluationCommands commands) => this.commands = commands;

    public override bool IsVisible(IMenuItemContext context) => GetSelectedFrame(context) != null;
    public override bool IsEnabled(IMenuItemContext context) => commands.UnavailableReason(GetSelectedFrame(context)) == null;
    public override void Execute(IMenuItemContext context) => commands.Open(GetSelectedFrame(context));

    private static DbgStackFrame? GetSelectedFrame(IMenuItemContext context)
    {
        if (context.CreatorObject.Object is not ListView list || list.SelectedItems.Count != 1)
            return null;

        var item = list.SelectedItem;
        var type = item?.GetType();
        if (type?.FullName != "dnSpy.Debugger.ToolWindows.CallStack.NormalStackFrameVM" ||
            type.Assembly.GetName().Name != "dnSpy.Debugger.x")
            return null;

        // The Call Stack row is internal. Use its frame directly so a different active row cannot be evaluated.
        return type.GetProperty("Frame")?.GetValue(item) as DbgStackFrame;
    }
}
