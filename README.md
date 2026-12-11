# Run All Threads for dnSpyEx

**Debug → Evaluate with All Threads…** evaluates an expression once in the selected stack frame. Other threads in that process can run during evaluation, so a method can receive a reply from a background worker.

## Install and use

1. Use the .NET 10 x64 build of [dnSpyEx 6.6.0](https://github.com/dnSpyEx/dnSpy/releases/tag/v6.6.0).
2. Download `RunAllThreads.zip` from [Releases](https://github.com/ebrevdo/dnspy-run-all-threads/releases) and extract it into dnSpyEx’s `bin\Extensions` folder. The DLL should be at `bin\Extensions\RunAllThreads\RunAllThreads.x.dll`.
3. Restart dnSpyEx. Pause a .NET Framework or modern .NET process at a managed breakpoint and select the frame to evaluate in.
4. Choose **Debug → Evaluate with All Threads…** or press **Ctrl+Alt+J**. From **Call Stack**, right-click a single frame and choose **Evaluate Once with All Threads…** to use that row. Check the process ID, thread, frame, and language in the dialog, then enter an expression and click **Evaluate**.

The dialog shows the outcome, elapsed time, and final debugger process state. For a returned `byte[]`, **Copy hex** copies the preview of up to 64 bytes and **Save bytes** writes the complete captured array. Both actions use the same captured value.

An expression can call methods and change debuggee state. Other threads may change state while the evaluation runs. The command gives dnSpyEx’s function evaluator a three-second timeout.

## Build

Use the .NET 10 SDK and point `DnSpyBinDir` at the `bin` folder from the dnSpyEx download.

```powershell
dotnet build src/RunAllThreads/RunAllThreads.csproj -c Release -t:PackagePlugin '-p:DnSpyBinDir=C:\Tools\dnSpyEx\bin'
```

The packaging target writes `artifacts/RunAllThreads.zip`. [GitHub Actions](https://github.com/ebrevdo/dnspy-run-all-threads/actions/workflows/package.yml) builds the ZIP on updates to `main` and publishes it to Releases for version tags such as `v0.1.0`.

## Smoke tests

Compile [the fixture](tests/SchedulingFixture.cs) with the Windows .NET Framework compiler.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /debug:full /optimize- /platform:x64 /out:SchedulingFixture.exe tests/SchedulingFixture.cs
.\SchedulingFixture.exe --control
```

The control should print `7319`. In dnSpyEx, launch the fixture without arguments, break at `SchedulingFixture.Checkpoint`, and use a fresh fixture process for each row.

| Action | Expected result |
| --- | --- |
| Evaluate `SchedulingFixture.EvaluateWorker()` in ordinary Watch using its refresh glyph | `-1` if the worker stays suspended. dnSpyEx may display it in hex. |
| Evaluate `SchedulingFixture.EvaluateWorker()` through this plugin | **Returned value** with `7319` and the fixture paused. |
| Evaluate `-1` through this plugin | **Returned value** with `-1`. |
| Evaluate `SchedulingFixture.ThrowException()` | **Expression threw** with an `InvalidOperationException` result. |
| Evaluate `SchedulingFixture.WaitPastDebuggerTimeout()` | **Debugger timed out** after the function evaluation budget. |
| Evaluate `SchedulingFixture.MakeTestBytes()` | A 256-byte array with a 64-byte preview. **Save bytes** writes bytes `00` through `FF` in order. |
| Resume the fixture from a separate debugger control while the dialog is open, then click **Evaluate** | **Stale frame**. |

For frame selection, pause two fixture processes. In the Call Stack for the second process, right-click the `Main` frame and open the command. The dialog should show the second process's PID and the `Main` frame, even if `Checkpoint` is still the active evaluation frame. Open the command again with **Ctrl+Alt+J** to check the active-frame path. Tab through the expression, Evaluate, result, any byte actions, and Close.

After saving the fixture byte array, verify the file using PowerShell.

```powershell
(Get-Item .\result.bin).Length
(Get-FileHash .\result.bin -Algorithm SHA256).Hash
```

Expect 256 bytes and SHA-256 `40aff2e9d2d8922e47afd4648e6967497158785fbd1da870e7110266bf944880`.

The worker test was verified with plugin v0.1.0 in dnSpyEx 6.6.0 (.NET 10 x64 host, .NET Framework x64 fixture). The byte snapshot tests run in CI with `dotnet run --project tests/ByteSnapshotTests/ByteSnapshotTests.csproj -c Release`.

## In-process evaluation

`EvaluationService` is the shared evaluator for both menu commands and code running inside dnSpyEx. It takes a specific paused `DbgStackFrame` and its `DbgLanguage`, serializes plugin evaluations, and returns an `EvaluationResult` with status, duration, value summary, and process state. Dispose the result after use to release any temporary byte snapshot.

## License

[GPL-3.0-or-later](LICENSE).
