using System.Diagnostics;
using System.Globalization;

await TraceProcessAsync("entry");
if (args.SequenceEqual(["--hold-sdk-config"]))
{
    using var locked = new FileStream(Environment.GetEnvironmentVariable("FAKE_SDK_FILE")!, FileMode.Open, FileAccess.Read, FileShare.Read);
    await PublishPidAsync(Environment.GetEnvironmentVariable("FAKE_SDK_LOCK_MARKER")!);
    await TraceProcessAsync("lock-acquired");
    await Task.Delay(TimeSpan.FromSeconds(30));
    return 0;
}

if (args.SequenceEqual(["--schema-orphan-child"]))
{
    await PublishPidAsync(Path.Combine(AppContext.BaseDirectory, "schema.child.pid"));
    await Task.Delay(TimeSpan.FromSeconds(30));
    return 0;
}

string? detachedMarker = Environment.GetEnvironmentVariable("FAKE_DETACHED_MARKER");
if (detachedMarker is not null)
{
    return await RunDetachedAsync(detachedMarker);
}

string? orphanMarker = Environment.GetEnvironmentVariable("FAKE_ORPHAN_MARKER");
if (orphanMarker is not null)
{
    return await RunOrphanAsync(orphanMarker);
}

string? childMarker = Environment.GetEnvironmentVariable("FAKE_CHILD_MARKER");
if (childMarker is not null)
{
    return await RunChildAsync(childMarker);
}

string name = Path.GetFileNameWithoutExtension(Environment.ProcessPath!).ToLowerInvariant();
if (name == "extractor")
{
    return await RunExtractorAsync(args);
}

await File.AppendAllTextAsync(Environment.GetEnvironmentVariable("FAKE_LOG")!, name + " " + string.Join("|", args) + "\n");
string? processLog = Environment.GetEnvironmentVariable("FAKE_PROCESS_LOG");
if (processLog is not null)
{
    await File.AppendAllTextAsync(processLog, Environment.ProcessPath! + "\n");
}

string? cwdLog = Environment.GetEnvironmentVariable("FAKE_CWD_LOG");
if (cwdLog is not null)
{
    await File.AppendAllTextAsync(cwdLog, Environment.CurrentDirectory + "\n");
}

await LogModulePathAsync(name);
await TraceProcessAsync("before-config");
await LogSdkConfigAsync(name);
await TraceProcessAsync("after-config");
await StartSdkLockAsync(name);
await TraceProcessAsync("after-lock");
await DelayBuildAsync(name);
await TraceProcessAsync("after-delay");

string? extractorLog = Environment.GetEnvironmentVariable("FAKE_EXTRACTOR_LOG");
if (name == "godot" && extractorLog is not null)
{
    await File.AppendAllTextAsync(extractorLog, (Environment.GetEnvironmentVariable("DW3_EXTRACTOR") ?? "<unset>") + "\n");
}

string variable = name == "dotnet" ? "FAKE_BUILD_EXIT" : "FAKE_GODOT_EXIT";
if (name == "dotnet" && args.Any(arg => arg.EndsWith("Dw3.Extractor.csproj", StringComparison.OrdinalIgnoreCase)))
{
    variable = "FAKE_EXTRACTOR_BUILD_EXIT";
}

return int.Parse(Environment.GetEnvironmentVariable(variable) ?? "0", CultureInfo.InvariantCulture);

static async Task LogModulePathAsync(string name)
{
    string? path = Environment.GetEnvironmentVariable("FAKE_PSMODULE_LOG");
    if (name == "dotnet" && path is not null)
    {
        await File.WriteAllTextAsync(path, Environment.GetEnvironmentVariable("PSModulePath") ?? "<unset>");
    }
}

static async Task TraceProcessAsync(string stage)
{
    string? path = Environment.GetEnvironmentVariable("FAKE_TRACE_FILE");
    if (path is not null)
    {
        string? name = Path.GetFileName(Environment.ProcessPath);
        await File.AppendAllTextAsync(path + "-" + Environment.ProcessId, $"{DateTime.UtcNow:O} pid={Environment.ProcessId} name={name} step={stage}\n");
    }
}

static async Task DelayBuildAsync(string name)
{
    if (name == "dotnet" && int.TryParse(Environment.GetEnvironmentVariable("FAKE_BUILD_DELAY_MS"), out int delay))
    {
        await Console.Error.WriteLineAsync("FAKE_BUILD_DELAY_STARTED");
        await Task.Delay(delay);
    }
}

static async Task StartSdkLockAsync(string name)
{
    string? marker = Environment.GetEnvironmentVariable("FAKE_SDK_LOCK_MARKER");
    if (name != "dotnet" || marker is null || File.Exists(marker))
    {
        return;
    }

    var start = new ProcessStartInfo(Environment.ProcessPath!, "--hold-sdk-config") { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["FAKE_SDK_FILE"] = Path.Combine(Environment.CurrentDirectory, "global.json");
    using Process child = Process.Start(start)!;
    while (!File.Exists(marker) && !child.HasExited)
    {
        await Task.Delay(20);
    }

    await File.WriteAllTextAsync(marker + ".alive", (!child.HasExited).ToString());
}

static async Task LogSdkConfigAsync(string name)
{
    string? path = Environment.GetEnvironmentVariable("FAKE_SDK_CONFIG_LOG");
    if (name == "dotnet" && path is not null)
    {
        await File.WriteAllTextAsync(path, await File.ReadAllTextAsync(Path.Combine(Environment.CurrentDirectory, "global.json")));
    }
}

static async Task PublishPidAsync(string marker)
{
    string temporary = marker + ".tmp";
    await File.WriteAllTextAsync(temporary, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
    File.Move(temporary, marker);
}

static async Task<int> RunChildAsync(string marker)
{
    if (Environment.GetEnvironmentVariable("FAKE_CHILD") == "1")
    {
        if (Environment.GetEnvironmentVariable("FAKE_SLOW_PID") == "1")
        {
            await File.WriteAllTextAsync(marker, string.Empty);
            await File.WriteAllTextAsync(marker + ".empty", "seen");
            await Task.Delay(TimeSpan.FromSeconds(4));
        }

        if (Environment.GetEnvironmentVariable("FAKE_SLOW_PID") == "1")
        {
            await File.WriteAllTextAsync(marker, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            await PublishPidAsync(marker);
        }

        await Task.Delay(TimeSpan.FromSeconds(60));
        return 0;
    }

    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["FAKE_CHILD"] = "1";
    using Process child = Process.Start(start)!;
    await Task.Delay(TimeSpan.FromSeconds(60));
    return 0;
}

static async Task<int> RunExtractorAsync(string[] arguments)
{
    string directory = AppContext.BaseDirectory;
    if (arguments.SequenceEqual(["--schema-version"]))
    {
        await RunSchemaAsync(directory);
    }
    else
    {
        if (File.Exists(Path.Combine(directory, "extract.gate")))
        {
            await WaitExtractorGateAsync(directory);
        }

        await File.WriteAllTextAsync(Path.Combine(directory, "extracted.txt"), string.Join("|", arguments));
        if (File.Exists(Path.Combine(directory, "extract.block")))
        {
            await RunBlockedExtractorAsync(directory);
        }
    }

    return 0;
}

static async Task RunSchemaAsync(string directory)
{
    if (File.Exists(Path.Combine(directory, "schema.oversize")))
    {
        Console.Write(new string('x', 16384));
        return;
    }

    if (File.Exists(Path.Combine(directory, "schema.block")))
    {
        await PublishPidAsync(Path.Combine(directory, "schema.block.pid"));
        await Task.Delay(TimeSpan.FromSeconds(30));
    }

    if (File.Exists(Path.Combine(directory, "schema.orphan")))
    {
        await StartSchemaOrphanAsync(directory);
    }

    Console.WriteLine(await File.ReadAllTextAsync(Path.Combine(directory, "schema.txt")));
}

static async Task StartSchemaOrphanAsync(string directory)
{
    using Process child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--schema-orphan-child") { UseShellExecute = false, CreateNoWindow = true })!;
    while (!File.Exists(Path.Combine(directory, "schema.child.pid")) && !child.HasExited)
    {
        await Task.Delay(20);
    }

    await File.WriteAllTextAsync(Path.Combine(directory, "schema.child.alive"), (!child.HasExited).ToString());
    await PublishPidAsync(Path.Combine(directory, "schema.parent.pid"));
}

static async Task WaitExtractorGateAsync(string directory)
{
    string gate = Path.Combine(directory, "extract.go");
    while (!File.Exists(gate))
    {
        await Task.Delay(20);
    }
}

static async Task RunBlockedExtractorAsync(string directory)
{
    await WaitExtractorGateAsync(directory);

    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["FAKE_CHILD_MARKER"] = Path.Combine(directory, "extract.child.pid");
    start.Environment["FAKE_CHILD"] = "1";
    using Process child = Process.Start(start)!;
    await Task.Delay(TimeSpan.FromSeconds(60));
}

static async Task<int> RunDetachedAsync(string marker)
{
    if (Environment.GetEnvironmentVariable("FAKE_DETACHED_CHILD") == "1")
    {
        await PublishPidAsync(marker);
        await Task.Delay(TimeSpan.FromSeconds(12));
        return 0;
    }

    var start = new ProcessStartInfo(Environment.ProcessPath!)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        RedirectStandardInput = true,
    };
    start.Environment["FAKE_DETACHED_CHILD"] = "1";
    using Process child = Process.Start(start)!;
    while (!File.Exists(marker) && !child.HasExited)
    {
        await Task.Delay(20);
    }

    await File.WriteAllTextAsync(marker + ".alive", (!child.HasExited).ToString());
    return 17;
}

static async Task<int> RunOrphanAsync(string marker)
{
    if (Environment.GetEnvironmentVariable("FAKE_ORPHAN_CHILD") == "1")
    {
        await PublishPidAsync(marker);
        await Task.Delay(TimeSpan.FromSeconds(12));
        return 0;
    }

    var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
    start.Environment["FAKE_ORPHAN_CHILD"] = "1";
    using Process child = Process.Start(start)!;
    while (!File.Exists(marker) && !child.HasExited)
    {
        await Task.Delay(20);
    }

    await File.WriteAllTextAsync(marker + ".alive", (!child.HasExited).ToString());
    return 17;
}
