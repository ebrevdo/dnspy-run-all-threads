using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using dnSpy.Contracts.Debugger;
using dnSpy.Contracts.Debugger.CallStack;
using dnSpy.Contracts.Debugger.DotNet.Evaluation;
using dnSpy.Contracts.Debugger.Engine.Evaluation;
using dnSpy.Contracts.Debugger.Engine.Evaluation.Internal;
using dnSpy.Contracts.Debugger.Evaluation;
using dnSpy.Contracts.Debugger.Text;

namespace RunAllThreads;

public enum EvaluationStatus
{
    Returned,
    Threw,
    DebuggerTimedOut,
    StaleFrame,
    Busy,
    InvalidRequest,
    DebuggerError
}

public sealed record EvaluationResult(EvaluationStatus Status, string DisplayValue, string? TypeName,
    TimeSpan Elapsed, int ProcessId, ulong ThreadId, ulong? ManagedThreadId, DbgProcessState FinalProcessState,
    ByteSnapshot? Bytes) : IDisposable
{
    public void Dispose() => Bytes?.Dispose();
}

[Export(typeof(EvaluationService))]
public sealed class EvaluationService
{
    private const DbgValueFormatterOptions ValueFormat = DbgValueFormatterOptions.Decimal |
        DbgValueFormatterOptions.NoDebuggerDisplay | DbgValueFormatterOptions.IntrinsicTypeKeywords;
    private const string StaleFrameMessage = "The selected stack frame is no longer paused. Reopen the command at a breakpoint.";
    private readonly string timeoutMessage;
    private int evaluating;

    private readonly record struct Outcome(EvaluationStatus Status, string Text, string? TypeName = null,
        ByteSnapshot? Bytes = null);

    private static Outcome StaleFrame => new(EvaluationStatus.StaleFrame, StaleFrameMessage);

    [ImportingConstructor]
    public EvaluationService(IPredefinedEvaluationErrorMessagesHelper messages)
    {
        timeoutMessage = messages.GetErrorMessage(PredefinedEvaluationErrorMessages.FuncEvalTimedOut);
    }

    internal static bool IsSupported(DbgRuntime runtime) =>
        runtime.Guid == PredefinedDbgRuntimeGuids.DotNetFramework_Guid ||
        runtime.Guid == PredefinedDbgRuntimeGuids.DotNet_Guid;

    internal static bool IsPaused(DbgStackFrame frame) =>
        !frame.IsClosed && !frame.Thread.IsClosed && frame.Process.State == DbgProcessState.Paused;

    internal static string DescribeFrame(DbgStackFrame frame, DbgLanguage language)
    {
        if (!IsPaused(frame))
            return "Frame unavailable";

        var context = language.CreateContext(frame, DbgEvaluationContextOptions.NoMethodBody);
        try
        {
            var writer = new DbgStringBuilderTextWriter();
            const DbgStackFrameFormatterOptions options = DbgStackFrameFormatterOptions.ModuleNames |
                DbgStackFrameFormatterOptions.DeclaringTypes | DbgStackFrameFormatterOptions.Namespaces |
                DbgStackFrameFormatterOptions.ParameterTypes | DbgStackFrameFormatterOptions.IP;
            language.Formatter.FormatFrame(new DbgEvaluationInfo(context, frame), writer, options, ValueFormat,
                CultureInfo.CurrentCulture);
            return writer.Text;
        }
        finally
        {
            context.Close();
        }
    }

    public EvaluationResult Evaluate(DbgStackFrame frame, DbgLanguage language, string expression)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(language);

        var started = Stopwatch.GetTimestamp();
        var process = frame.Process;
        var thread = frame.Thread;
        var outcome = EvaluateOnce(frame, language, expression);

        return new EvaluationResult(outcome.Status, outcome.Text, outcome.TypeName, Stopwatch.GetElapsedTime(started),
            process.Id, thread.Id, thread.ManagedId, process.State, outcome.Bytes);
    }

    private Outcome EvaluateOnce(DbgStackFrame frame, DbgLanguage language, string expression)
    {
        if (!IsPaused(frame))
            return StaleFrame;
        if (string.IsNullOrWhiteSpace(expression) || !IsSupported(frame.Runtime) || !frame.HasFunctionToken ||
            frame.Runtime.RuntimeKindGuid != language.RuntimeKindGuid)
            return new(EvaluationStatus.InvalidRequest, "Select a managed frame and enter an expression.");
        if (Interlocked.CompareExchange(ref evaluating, 1, 0) != 0)
            return new(EvaluationStatus.Busy, "Another evaluation is in progress.");

        try
        {
            return IsPaused(frame) ? EvaluateExpression(frame, language, expression) : StaleFrame;
        }
        catch (Exception exception)
        {
            return IsPaused(frame) ? new(EvaluationStatus.DebuggerError, exception.Message) : StaleFrame;
        }
        finally
        {
            Volatile.Write(ref evaluating, 0);
        }
    }

    private Outcome EvaluateExpression(DbgStackFrame frame, DbgLanguage language, string expression)
    {
        var context = language.CreateContext(frame, DbgEvaluationContextOptions.RunAllThreads,
            funcEvalTimeout: TimeSpan.FromSeconds(3));
        try
        {
            var info = new DbgEvaluationInfo(context, frame);
            var evaluation = language.ExpressionEvaluator.Evaluate(info, expression, DbgEvaluationOptions.Expression, state: null);
            if (evaluation.Value is not { } value)
            {
                if (evaluation.Error == timeoutMessage)
                    return new(EvaluationStatus.DebuggerTimedOut, timeoutMessage);
                if (!IsPaused(frame))
                    return StaleFrame;
                return new(EvaluationStatus.DebuggerError, evaluation.Error ?? "The expression returned no value.");
            }

            try
            {
                var dotNetValue = value.GetDotNetValue();
                var typeName = dotNetValue?.Type.ToString();
                if (!evaluation.IsThrownException && CaptureBytes(frame, dotNetValue) is { } bytes)
                {
                    var preview = bytes.PreviewIsTruncated ? " (preview)" : "";
                    return new(EvaluationStatus.Returned, $"{bytes.Length:N0} bytes{preview}\n{bytes.PreviewHex}",
                        typeName, bytes);
                }

                var writer = new DbgStringBuilderTextWriter();
                language.Formatter.FormatValue(info, writer, value, ValueFormat, CultureInfo.CurrentCulture);
                return new(evaluation.IsThrownException ? EvaluationStatus.Threw : EvaluationStatus.Returned,
                    writer.Text, typeName);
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

    private static ByteSnapshot? CaptureBytes(DbgStackFrame frame, DbgDotNetValue? value)
    {
        if (value == null || value.IsNull || !value.Type.IsSZArray ||
            value.Type.GetElementType() != value.Type.AppDomain.System_Byte)
            return null;
        if (!value.GetArrayCount(out var count))
            throw new IOException("The debugger could not determine the byte array length.");

        return ByteSnapshot.Capture(count, index =>
        {
            if (!IsPaused(frame))
                throw new InvalidOperationException(StaleFrameMessage);

            var element = value.GetArrayElementAt(index);
            using var elementValue = element.Value;
            if (element.IsNormalResult && elementValue?.GetRawValue() is { HasRawValue: true, RawValue: byte item })
                return item;

            throw new IOException(element.ErrorMessage ?? $"The debugger could not read byte {index}.");
        });
    }
}
