# Run All Threads for dnSpyEx

**Debug → Evaluate with All Threads…** evaluates an expression once in the selected stack frame. Other threads in that process can run during evaluation, so a method can receive a reply from a background worker.

## Install and use

1. Use the .NET 10 x64 build of [dnSpyEx 6.6.0](https://github.com/dnSpyEx/dnSpy/releases/tag/v6.6.0).
2. Download `RunAllThreads.zip` from [Releases](https://github.com/ebrevdo/dnspy-run-all-threads/releases) and extract it into dnSpyEx’s `bin\Extensions` folder. The DLL should be at `bin\Extensions\RunAllThreads\RunAllThreads.x.dll`.
3. Restart dnSpyEx. Pause a .NET Framework or modern .NET process at a managed breakpoint and select the frame to evaluate in.
4. Choose **Debug → Evaluate with All Threads…**, enter an expression in the selected debugger language, and click **Evaluate**. Each click requests one evaluation and displays its result or error.

An expression can call methods and change debuggee state. Other threads may change state while the evaluation runs. The command gives dnSpyEx’s function evaluator a three-second timeout.

## Build

Use the .NET 10 SDK and point `DnSpyBinDir` at the `bin` folder from the dnSpyEx download.

```powershell
dotnet build src/RunAllThreads/RunAllThreads.csproj -c Release -t:PackagePlugin '-p:DnSpyBinDir=C:\Tools\dnSpyEx\bin'
```

The packaging target writes `artifacts/RunAllThreads.zip`. [GitHub Actions](https://github.com/ebrevdo/dnspy-run-all-threads/actions/workflows/package.yml) builds the ZIP on updates to `main` and publishes it to Releases for version tags such as `v0.1.0`.

## Worker-thread smoke test

Compile [the fixture](tests/SchedulingFixture.cs) with the Windows .NET Framework compiler.

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /debug:full /optimize- /platform:x64 /out:SchedulingFixture.exe tests/SchedulingFixture.cs
.\SchedulingFixture.exe --control
```

The control should print `7319`. In dnSpyEx, start the fixture without arguments and break at `SchedulingFixture.Checkpoint`. Evaluate `SchedulingFixture.EvaluateWorker()` through the plugin. It should return `7319` while paused. A regular Watch evaluation of the same method in a fresh fixture process returns `-1` if the worker stays suspended. Run one evaluation per fixture process.

## License

[GPL-3.0-or-later](LICENSE).
