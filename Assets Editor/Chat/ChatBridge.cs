using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Assets_Editor;

internal sealed class ChatBridge(Dispatcher dispatcher, Action<JObject> receive) : IDisposable
{
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Assets Editor", "Chat");
    private static readonly string EnvironmentPath = Path.Combine(Root, "copilot-env");
    private static readonly string LocalPython = Path.Combine(EnvironmentPath, "Scripts", "python.exe");
    private readonly SemaphoreSlim sending = new(1);
    private Process? process;

    private static ProcessStartInfo Python(bool system, params string[] arguments)
    {
        Directory.CreateDirectory(Root);
        var python = !system && File.Exists(LocalPython) ? LocalPython :
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                .Select(p => p.Trim(' ', '"')).Where(Path.IsPathFullyQualified)
                .Where(p => !p.EndsWith("WindowsApps", StringComparison.OrdinalIgnoreCase))
                .Select(p => Path.Combine(p, "python.exe")).FirstOrDefault(File.Exists);
        if (python == null)
            throw new InvalidOperationException("Install Python 3.11+ on PATH and restart Assets Editor.");
        var info = new ProcessStartInfo(python)
        {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("-I");
        info.ArgumentList.Add("-B");
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        foreach (var key in info.Environment.Keys.ToArray())
            if (key.Contains("TOKEN", StringComparison.OrdinalIgnoreCase) || key.Contains("API_KEY", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("COPILOT_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase)
                || key is "NODE_OPTIONS" or "NODE_PATH" or "BROWSER")
                info.Environment.Remove(key);
        info.Environment["CODEX_HOME"] = Directory.CreateDirectory(Path.Combine(Root, "codex")).FullName;
        info.Environment["COPILOT_HOME"] = Directory.CreateDirectory(Path.Combine(Root, "copilot")).FullName;
        info.Environment["NoDefaultCurrentDirectoryInExePath"] = "1";
        return info;
    }

    internal static async Task InstallCopilot()
    {
        async Task Run(bool system, params string[] args)
        {
            using var child = Process.Start(Python(system, args));
            child.StandardInput.Close();
            child.BeginErrorReadLine();
            child.BeginOutputReadLine();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!child.HasExited) child.Kill(true);
                throw new TimeoutException("Copilot setup timed out. Check your connection and try again.");
            }
            if (child.ExitCode != 0)
                throw new InvalidOperationException("Copilot setup failed. Check Python, network and the setup instructions.");
        }
        await Run(true, "-m", "venv", EnvironmentPath);
        await Run(false, "-m", "pip", "install", "--no-input", "microsoft-copilot-sdk==2.0.11");
        await Run(false, "-m", "copilot", "download-runtime", "--in-process");
    }

    public void Start()
    {
        if (process != null) return;
        try
        {
            var script = Path.Combine(AppContext.BaseDirectory, "Chat", "asset_chat.py");
            if (!File.Exists(script)) throw new FileNotFoundException("Missing Chat/asset_chat.py.");
            process = Process.Start(Python(false, "-u", script));
            process.BeginErrorReadLine();
            _ = Read(process);
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    private async Task Read(Process child)
    {
        try
        {
            while (await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line)
            {
                var message = JObject.Parse(line);
                await dispatcher.InvokeAsync(() => { if (process == child) receive(message); });
            }
        }
        catch (Exception) { /* Report the disconnect without echoing private transport data. */ }
        if (!dispatcher.HasShutdownStarted)
            await dispatcher.InvokeAsync(() =>
            {
                if (process == child) Fail("Chat disconnected. Check Python 3.11+ and refresh in Preferences.");
            });
    }

    public async void Send(object message)
    {
        var child = process;
        if (child == null) { Start(); return; }
        await sending.WaitAsync();
        try
        {
            if (child == process)
                await child.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(message, Formatting.None));
        }
        catch (Exception) { if (child == process) Fail("Chat connection lost. Refresh in Preferences."); }
        finally { sending.Release(); }
    }

    private void Fail(string message)
    {
        Dispose();
        receive(new JObject { ["event"] = "offline", ["text"] = message });
    }

    public void Dispose()
    {
        var child = process;
        process = null;
        if (child == null) return;
        _ = Task.Run(() =>
        {
            using (child)
            {
                try
                {
                    child.StandardInput.Close();
                    if (!child.WaitForExit(4000)) child.Kill(true);
                }
                catch (InvalidOperationException) { }
                catch (IOException) { }
            }
        });
    }
}
