using System;
using System.Runtime.CompilerServices;
using System.Threading;

public static class SchedulingFixture
{
    private static readonly ManualResetEvent WorkerReady = new ManualResetEvent(false);
    private static readonly AutoResetEvent RequestReady = new AutoResetEvent(false);
    private static readonly AutoResetEvent ReplyReady = new AutoResetEvent(false);
    private static int reply;

    public static int Main(string[] args)
    {
        var worker = new Thread(ReplyToRequest) { IsBackground = true };
        worker.Start();
        if (!WorkerReady.WaitOne(TimeSpan.FromSeconds(5)))
            throw new TimeoutException("The fixture worker did not start.");

        if (args.Length == 1 && args[0] == "--control")
        {
            int result = EvaluateWorker();
            Console.WriteLine(result);
            return result == 7319 ? 0 : 1;
        }

        Checkpoint();
        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    public static void Checkpoint()
    {
        GC.KeepAlive(WorkerReady);
    }

    public static int EvaluateWorker()
    {
        RequestReady.Set();
        return ReplyReady.WaitOne(700) ? reply : -1;
    }

    public static int ThrowException()
    {
        throw new InvalidOperationException("Fixture exception.");
    }

    public static int WaitPastDebuggerTimeout()
    {
        Thread.Sleep(4500);
        return 7319;
    }

    public static byte[] MakeTestBytes()
    {
        var bytes = new byte[256];
        for (int index = 0; index < bytes.Length; index++)
            bytes[index] = (byte)index;
        return bytes;
    }

    private static void ReplyToRequest()
    {
        WorkerReady.Set();
        RequestReady.WaitOne();
        reply = 7319;
        ReplyReady.Set();
    }
}
