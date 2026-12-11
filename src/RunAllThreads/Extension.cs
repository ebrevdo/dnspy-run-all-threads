using System.ComponentModel.Composition;
using dnSpy.Contracts.App;
using dnSpy.Contracts.Debugger;
using dnSpy.Contracts.Debugger.CallStack;
using dnSpy.Contracts.Debugger.Evaluation;
using dnSpy.Contracts.Extension;
using dnSpy.Contracts.Menus;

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

[ExportMenuItem(OwnerGuid = MenuConstants.APP_MENU_DEBUG_GUID,
    Group = MenuConstants.GROUP_APP_MENU_DEBUG_CONTINUE, Order = 100,
    Header = "Evaluate with All Threads…")]
internal sealed class EvaluateCommand : MenuItemBase
{
    private readonly IAppWindow appWindow;
    private readonly DbgCallStackService callStack;
    private readonly DbgLanguageService languages;

    [ImportingConstructor]
    public EvaluateCommand(IAppWindow appWindow, DbgCallStackService callStack, DbgLanguageService languages)
    {
        this.appWindow = appWindow;
        this.callStack = callStack;
        this.languages = languages;
    }

    public override bool IsEnabled(IMenuItemContext context) => GetPausedFrame() != null;

    public override void Execute(IMenuItemContext context)
    {
        var frame = GetPausedFrame();
        if (frame == null)
            return;

        var language = languages.GetCurrentLanguage(frame.Runtime.RuntimeKindGuid);
        var dialog = new EvaluationDialog(frame, language) { Owner = appWindow.MainWindow };
        dialog.ShowDialog();
    }

    private DbgStackFrame? GetPausedFrame()
    {
        var frame = callStack.ActiveFrame;
        if (frame == null || frame.IsClosed || frame.Runtime.Process.IsRunning)
            return null;

        var runtime = frame.Runtime.Guid;
        return runtime == PredefinedDbgRuntimeGuids.DotNetFramework_Guid ||
            runtime == PredefinedDbgRuntimeGuids.DotNet_Guid ? frame : null;
    }
}
