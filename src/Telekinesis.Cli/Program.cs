using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telekinesis.Cli;

// telekinesis            → run the MCP server on stdio (full mode)
// telekinesis --read-only → MCP server, perception tools only ("clairvoyant mode")
// telekinesis doctor     → diagnose the environment and exit
// telekinesis setup      → print the platform setup steps (udev rule, TCC, ...) and exit
// telekinesis probe ...  → exercise the backend from the terminal (VM validation)

// --help / --version (issue #55). FIRST, because everything below either
// dispatches a subcommand or falls through to the stdio MCP server — which is what
// used to happen to `telekinesis --help`: it started the server and waited on
// stdin, indistinguishable from a hang.
//
// The rule: a help word as the first argument always wins. Anywhere ELSE it only
// wins when a one-shot verb does not own the line, because those forward their
// operands verbatim — `launch app.exe --help` must reach the launched program, and
// `apps --help` must still list applications.
//
// See Usage.IsHelpRequest for the rule and why a help word in a flag's VALUE
// position must NOT count (it turned `assert --name help` into a silent exit 0).
if (Usage.IsHelpRequest(args, OneShot.CanHandle))
{
    Console.WriteLine(Usage.Text);
    return 0;
}

if (Usage.IsVersionRequest(args))
{
    Console.WriteLine(Usage.Version);
    return 0;
}

#if !WINDOWS
// The dotnet-tool package can only target plain net10.0 (PackAsTool rejects the
// -windows TFM), but the UIA backend needs the desktop framework. The tool build
// therefore bundles the net10.0-windows publish under win/ and, on Windows,
// re-execs it with stdio inherited — MCP-over-stdio passes straight through.
if (OperatingSystem.IsWindows())
{
    var winPayload = Path.Combine(AppContext.BaseDirectory, "win", "Telekinesis.Cli.dll");
    if (File.Exists(winPayload))
    {
        var psi = new System.Diagnostics.ProcessStartInfo("dotnet") {UseShellExecute = false};
        psi.ArgumentList.Add(winPayload);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var child = System.Diagnostics.Process.Start(psi)!;
        await child.WaitForExitAsync();
        return child.ExitCode;
    }
}
#endif

// telekinesis <verb> … → stateless one-shot CLI: JSON to stdout, exit code = status.
// Shell-only automation (SSH, cron, CI) with no MCP client — see docs/HEADLESS-CLI.md.
// Dispatched on the FIRST arg, and before the Contains() checks below, so operands
// that happen to say "probe" etc. are never hijacked.
if (OneShot.CanHandle(args.FirstOrDefault()))
    return await OneShot.RunAsync(args);

if (args.Contains("probe"))
    return await Probe.RunAsync(args);

// telekinesis repl [--enable-actions] → persistent session, commands on stdin, per-command timing
if (args.Contains("repl"))
    return await Repl.RunAsync(args);

// telekinesis run <scenario.json> [--enable-actions] → scripted demo with captions, 0/1 exit
if (args.FirstOrDefault() == "run")
    return await ScenarioRunner.RunAsync(args.Skip(1).ToArray());

// telekinesis pilot "<goal>" --app pid:N [--max-steps N] [--dry-run] --enable-actions
// The local UI brain (issue #10): a small local model plans one schema-constrained
// action per step over a compact candidate list; every step is trace-logged.
if (args.FirstOrDefault() == "pilot")
{
    string? POpt(string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    var goal = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
    var app = POpt("--app");
    var dryRun = args.Contains("--dry-run");
    if (goal is null || app is null)
    {
        Console.Error.WriteLine("Usage: telekinesis pilot \"<goal>\" --app pid:N [--max-steps N] [--brain ollama|jev] [--model name] [--dry-run] --enable-actions");
        return 2;
    }
    if (!dryRun && !args.Contains("--enable-actions"))
    {
        Console.Error.WriteLine("Refusing to act without --enable-actions (use --dry-run to plan without executing).");
        return 2;
    }
    var (brain, brainReady, brainHint) = await BrainFactory.CreateAsync(POpt("--brain"), POpt("--brain-url"), POpt("--model"));
    using var brainHandle = brain;
    if (!brainReady)
    {
        Console.Error.WriteLine(brainHint);
        return 1;
    }
    await using var pilotProvider = new BackendProvider();
    var pilotBackend = await pilotProvider.GetConnectedAsync();
    Console.WriteLine($"■ pilot: \"{goal}\" on {app} via {brain!.Name}{(dryRun ? " (dry-run)" : "")}\n");
    var outcome = await Telekinesis.Pilot.PilotLoop.RunAsync(
        pilotBackend, brain!, app, goal,
        maxSteps: int.TryParse(POpt("--max-steps"), out var ms) ? ms : 12,
        dryRun: dryRun, say: Console.WriteLine);
    Console.WriteLine($"\n{(outcome.Success ? "✓" : "✗")} {outcome.Reason} after {outcome.Steps} step(s). "
        + $"Trace: {outcome.TraceFile}");
    return outcome.Success ? 0 : 1;
}

// telekinesis pilot-eval <trace.jsonl> [--model name] — replay a recorded trace
// through a brain without touching the UI; report agreement + latency.
if (args.FirstOrDefault() == "pilot-eval")
{
    var traceFile = args.Skip(1).FirstOrDefault(a => a.EndsWith(".jsonl"));
    if (traceFile is null || !File.Exists(traceFile))
    {
        Console.Error.WriteLine("Usage: telekinesis pilot-eval <trace.jsonl> [--brain ollama|jev] [--model name] [--brain-url url]");
        return 2;
    }
    string? EOpt(string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    var (evalBrain, evalReady, evalHint) = await BrainFactory.CreateAsync(EOpt("--brain"), EOpt("--brain-url"), EOpt("--model"));
    using var evalHandle = evalBrain;
    if (!evalReady)
    {
        Console.Error.WriteLine(evalHint);
        return 1;
    }
    Console.WriteLine($"■ replaying {traceFile} through {evalBrain!.Name}");
    var eval = await Telekinesis.Pilot.PilotEval.ReplayAsync(traceFile, evalBrain!, Console.WriteLine);
    Console.WriteLine($"\nsteps={eval.Steps} agreed={eval.Agreed} invalid={eval.Invalid} "
        + $"agreement={eval.AgreementRate:P0} latency median={eval.MedianMs} ms p95={eval.P95Ms} ms");
    return 0;
}

// telekinesis assert --role Button --name Save [--app id] [--must-be visible] [--timeout-ms 5000]
// CI contract: exit 0 when the condition holds within the timeout, 1 otherwise.
if (args.FirstOrDefault() == "assert")
{
    // Same wrong-session trap as the one-shot verbs (docs/HEADLESS-CLI.md).
    if (WindowsSession.NeedsRelay())
    {
        Console.Error.WriteLine("[telekinesis] non-interactive session detected — relaying via the console session.");
        return await OneShot.RelayAsync(args);
    }
    string? Opt(string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    await using var assertProvider = new BackendProvider();
    try
    {
        var backend = await assertProvider.GetConnectedAsync();
        var result = await Telekinesis.Cli.AssertTools.RunAsync(
            backend, Opt("--role"), Opt("--name"), Opt("--app"), Opt("--must-be"),
            int.TryParse(Opt("--timeout-ms"), out var t) ? t : 3000);
        Console.WriteLine(result.Ok
            ? $"ok: [{result.Matched!.Role}] \"{result.Matched.Name}\" after {result.WaitedMs} ms"
            : $"FAILED: no match within {result.WaitedMs} ms");
        return result.Ok ? 0 : 1;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"assert failed: {ex.Message}");
        return 1;
    }
}

// telekinesis serve --sse [--port N] [--enable-actions] → HTTP/SSE transport.
// Remote posture is read-only by default: action tools require the explicit flag.
// Binds localhost only — deploy behind an authenticated tunnel (docs/REMOTE.md).
if (args.FirstOrDefault() == "serve")
{
    var portIdx = Array.IndexOf(args, "--port");
    var port = portIdx >= 0 && portIdx + 1 < args.Length && int.TryParse(args[portIdx + 1], out var p) ? p : 3001;
    var enableActions = args.Contains("--enable-actions");

    var web = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
    web.Logging.ClearProviders();
    web.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
    web.Services.AddSingleton<BackendProvider>();
    web.Services.AddSingleton<VisionMemoryService>();
    web.Services.AddSingleton<ConsoleSessionService>();
    web.Services.AddSingleton<CdpSessionService>();
    var sse = web.Services.AddMcpServer().WithHttpTransport()
        .WithTools([typeof(PerceptionTools), typeof(AssertTools), .. ProviderRegistry.Default.TrustedToolTypes]);
    if (enableActions)
        sse.WithTools([typeof(ActionTools), typeof(CredentialTools), typeof(ConsoleTools),
            .. Telekinesis.Cli.Providers.CdpProvider.ActionToolTypes, .. ProviderRegistry.Default.ExternalToolTypes]);

    var app = web.Build();
    Microsoft.AspNetCore.Builder.McpEndpointRouteBuilderExtensions.MapMcp(app);
    Console.Error.WriteLine($"[telekinesis] serving MCP over HTTP on http://127.0.0.1:{port} "
        + (enableActions ? "(actions ENABLED)" : "(read-only — start with --enable-actions to allow actions)"));
    Console.Error.WriteLine($"[telekinesis] audit log: {Telekinesis.Cli.AuditLog.Path}");
    await app.RunAsync($"http://127.0.0.1:{port}");
    return 0;
}

if (args.Contains("doctor"))
{
    await using var provider = new BackendProvider();
    Telekinesis.Abstractions.IAccessibilityBackend backend;
    try
    {
        backend = provider.GetOrCreateUnconnected();
    }
    catch (PlatformNotSupportedException ex)
    {
        Console.WriteLine($"Telekinesis doctor — {ex.Message}");
        return 1;
    }
    var report = await backend.DiagnoseAsync();
    Console.WriteLine($"Telekinesis doctor — backend: {backend.Name}");
    foreach (var item in report.Items)
    {
        Console.WriteLine($"  [{(item.Ok ? "ok" : "!!")}] {item.Check}: {item.Detail}");
        if (!item.Ok && item.Remedy is not null)
            Console.WriteLine($"       fix: {item.Remedy}");
    }
    // Vision tier is optional — report it, but never block readiness on it.
    using (var parser = new Telekinesis.Vision.OmniParserClient())
    {
        var visionOk = await parser.ProbeAsync();
        Console.WriteLine($"  [{(visionOk ? "ok" : "--")}] vision: OmniParser sidecar at {parser.BaseUrl} "
            + (visionOk ? "is reachable." : $"not reachable (optional; see docs/VISION.md)."));
    }

    // CDP tier: optional and off by default — report it, never block readiness on it.
    if (!CdpSessionService.Enabled)
        Console.WriteLine($"  [--] cdp: off (set {CdpSessionService.EnabledEnvVar}=1 for the browser DevTools tier; see docs/BROWSERS.md).");
    else if (await CdpSessionService.ProbeAsync() is { } browserVersion)
    {
        var pages = 0;
        try { pages = (await CdpSessionService.ListTargetsAsync()).Count(t => t.Type == "page"); }
        catch { /* endpoint answered /json/version but not /json/list — still report it */ }
        Console.WriteLine($"  [ok] cdp: {browserVersion} at {CdpSessionService.Endpoint} — {pages} page target(s).");
    }
    else
        Console.WriteLine($"  [--] cdp: enabled but nothing answers at {CdpSessionService.Endpoint} "
            + $"(start the browser with --remote-debugging-port={CdpSessionService.Port}; optional, see docs/BROWSERS.md).");
    // Provider plugins: which are loaded, and whether any came from outside the
    // tree. External assemblies run with the server's full power — flag them.
    foreach (var entry in Telekinesis.Cli.ProviderRegistry.Default.Entries)
        Console.WriteLine(entry.External
            ? $"  [!!] provider: {entry.Plugin.Name} (priority {entry.Plugin.Priority}) — EXTERNAL, unsigned, loaded from {entry.Origin}. It has the same power as the server itself."
            : $"  [ok] provider: {entry.Plugin.Name} (priority {entry.Plugin.Priority}, built-in).");
    foreach (var warning in Telekinesis.Cli.ProviderRegistry.Default.LoadWarnings)
        Console.WriteLine($"  [--] provider: {warning}");

    // Browsers publish their pages into the tree only once renderer accessibility
    // is active (Chromium activates it lazily). Report each running browser.
    try
    {
        var connected = await provider.GetConnectedAsync();
        foreach (var app in await connected.ListApplicationsAsync())
        {
            if (app.ProcessId is not { } pid) continue;
            string name;
            try { name = System.Diagnostics.Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); }
            catch { continue; }
            if (name is not ("msedge" or "chrome" or "chromium" or "firefox" or "brave" or "vivaldi" or "opera")) continue;

            var doc = await Telekinesis.Cli.BrowserPages.FindDocumentAsync(connected, app.Id, titleContains: null, default);
            var realized = false;
            if (doc is not null)
            {
                var node = await connected.ReadElementAsync(doc.Ref);
                realized = node.ChildCount > 0;
            }
            Console.WriteLine(realized
                ? $"  [ok] browser: {name} ({app.Id}) — page accessibility active."
                : $"  [--] browser: {name} ({app.Id}) — page tree not realized. Chromium builds it lazily; read_page warms it, or relaunch with --force-renderer-accessibility.");
        }
    }
    catch { /* browser check is best-effort; never blocks readiness */ }

    Console.WriteLine(report.Ready ? "Ready." : "Not ready — fix the items above.");
    return report.Ready ? 0 : 1;
}

// telekinesis memory            → perceptual-memory stats
// telekinesis memory export --out <dir> → dump as a training-ready dataset
if (args.Contains("memory"))
{
    var memoryService = new VisionMemoryService();
    if (memoryService.Memory is null)
    {
        Console.Error.WriteLine("Perceptual memory is not available on this platform yet.");
        return 1;
    }
    if (args.Contains("export"))
    {
        var outIdx = Array.IndexOf(args, "--out");
        if (outIdx < 0 || outIdx + 1 >= args.Length)
        {
            Console.Error.WriteLine("Usage: telekinesis memory export --out <dir>");
            return 2;
        }
        var count = memoryService.Memory.Export(args[outIdx + 1]);
        Console.WriteLine($"Exported {count} grounded sample(s) to {args[outIdx + 1]} (dataset.jsonl + crops/).");
        return 0;
    }
    var (parses, anchors, dir) = memoryService.Memory.Stats();
    Console.WriteLine($"Perceptual memory at {dir}");
    Console.WriteLine($"  cached parses : {parses}");
    Console.WriteLine($"  anchors       : {anchors}");
    Console.WriteLine("Export as a training dataset with: telekinesis memory export --out <dir>");
    return 0;
}

if (args.Contains("setup"))
{
    Console.WriteLine(
        """
        Telekinesis setup
        =================
        Linux — input injection needs /dev/uinput access:
          sudo tee /etc/udev/rules.d/99-telekinesis-uinput.rules <<'EOF'
          KERNEL=="uinput", GROUP="input", MODE="0660"
          EOF
          sudo usermod -aG input $USER   # then log out and back in
          sudo udevadm control --reload-rules && sudo udevadm trigger

        Linux — the accessibility bus must be enabled:
          gsettings set org.gnome.desktop.interface toolkit-accessibility true
          (Electron/Chromium apps additionally need --force-renderer-accessibility)

        macOS — grant Accessibility permission to the terminal or host process in
          System Settings > Privacy & Security > Accessibility. The grant follows the
          binary's code signature, so granting the TERMINAL is the stable choice while
          developing. See docs/RUNNING-ON-MACOS.md.

        Windows — no setup usually required; run elevated to reach elevated apps.
          Over SSH you land in session 0 and see no windows. The one-shot verbs (apps,
          tree, find, click, set-text, ...) and `assert` relay into the console session
          automatically; probe, repl, run and pilot do NOT — run those at the console.
          See docs/HEADLESS-CLI.md.

        Full command, flag and environment-variable reference: docs/CLI.md
        """);
    return 0;
}

// Nothing below here is a subcommand: this is the stdio MCP server, whose only
// option is --read-only. An unrecognized flag must NOT be ignored (issue #52) —
// silently dropping a typo'd `--readonly` starts the server in FULL ACTION mode
// when the operator plainly meant the opposite. `serve --sse` already fails the
// safe way (actions need an explicit --enable-actions); stdio is the one that
// defaults dangerous, so it refuses instead of guessing.
{
    // A bare word first is a command somebody meant (`telekinesis read-window`), never a host argument, which has a
    // prefix or an `=`. Starting a server that waits on stdin, with actions enabled, looks like a hang.
    if (args.Length > 0 && args[0].Length > 0 && args[0].All(c => char.IsAsciiLetter(c) || c == '-') && args[0][0] != '-')
    {
        Console.Error.WriteLine($"Unknown command '{args[0]}'. Try: telekinesis --help");
        return 2;
    }

    // Scope: ONLY near-misses of the safety flag itself. Rejecting every unknown
    // --flag would also reject the Generic Host's own config arguments
    // (--environment, --Logging:LogLevel:Default …), which Host
    // .CreateApplicationBuilder(args) below legitimately consumes — so unrelated
    // arguments keep passing through exactly as before, and only the dangerous
    // ambiguity is refused.
    // Keep only the letters: every prefix and separator a typo can use (- _ . /
    // and the em-dash a README paste leaves behind) falls out at once.
    static string Canonical(string s) =>
        new string(s.Split('=')[0].Where(char.IsAsciiLetter).ToArray()).ToLowerInvariant();

    var nearMiss = args.FirstOrDefault(a => a != "--read-only" && Canonical(a) == "readonly");
    if (nearMiss is not null)
    {
        // Catches --readonly, --read_only, --read.only, -read-only, /read-only,
        // —read-only, --READ-ONLY and --read-only=false — every one of which used to
        // be silently ignored, which meant starting with actions ENABLED.
        Console.Error.WriteLine($"Unrecognized option '{nearMiss}'. Did you mean --read-only?");
        Console.Error.WriteLine(
            "Refusing to start rather than silently running with actions enabled (issue #52).");
        return 2;
    }
}

var readOnly = args.Contains("--read-only");

var builder = Host.CreateApplicationBuilder(args);
// stdout carries the MCP protocol — all logging must go to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton<BackendProvider>();
builder.Services.AddSingleton<VisionMemoryService>();
builder.Services.AddSingleton<ConsoleSessionService>();
builder.Services.AddSingleton<CdpSessionService>();

var mcp = builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools([typeof(PerceptionTools), typeof(AssertTools), .. ProviderRegistry.Default.TrustedToolTypes]);

if (!readOnly)
    mcp.WithTools([typeof(ActionTools), typeof(CredentialTools), typeof(ConsoleTools),
        .. Telekinesis.Cli.Providers.CdpProvider.ActionToolTypes, .. ProviderRegistry.Default.ExternalToolTypes]);

await builder.Build().RunAsync();
return 0;
