using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>
/// <c>sinew serve [file]</c>: runs the file as a report and serves it at http://localhost:PORT. When the script
/// or a file in its folder changes, it runs again and the page in the browser reloads by itself.
/// </summary>
internal static class ServeCommand
{
    private const int DefaultPort = 4747;
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(300);
    private static readonly string[] SkippedFolders = [".git", ".sinew", "bin", "obj", "node_modules"];

    public static int Run(string[] args)
    {
        int separator = Array.IndexOf(args, "--");
        string[] own = separator < 0 ? args : args[..separator];
        var scriptArguments = separator < 0 ? [] : args[(separator + 1)..];
        string? file = null;
        string? environment = null;
        int port = DefaultPort;
        bool open = false;
        for (int i = 0; i < own.Length; i++)
        {
            switch (own[i])
            {
                case "--port":
                    if (i + 1 >= own.Length || !int.TryParse(own[++i], NumberStyles.None, CultureInfo.InvariantCulture, out port) || port is < 1 or > 65535)
                    {
                        return Fail("--port needs a number from 1 to 65535, such as --port 8080");
                    }

                    break;
                case "--env":
                    if (i + 1 >= own.Length)
                    {
                        return Fail("--env needs a name, such as --env prod (reads .env.prod)");
                    }

                    environment = own[++i];
                    break;
                case "--open":
                    open = true;
                    break;
                case "--help" or "-h":
                    Console.WriteLine($"""
                        Usage: sinew serve [file.snw] [--port {DefaultPort}] [--open] [--env name] [-- arguments for the script]

                        Runs the file as a report and serves it at http://localhost:{DefaultPort}. What the script
                        shows, prints and writes with text becomes the page. When the script or a file in its
                        folder changes, it runs again and the browser reloads. Questions take their defaults.
                        Ctrl+C stops.

                          --port n     serve on another port
                          --open       open the page in the browser
                          --env name   also read secrets from .env.<name>
                        """);
                    return 0;
                default:
                    if (own[i].StartsWith('-'))
                    {
                        return Fail($"unknown option '{own[i]}' for sinew serve; arguments for the script go after --");
                    }

                    if (file is not null)
                    {
                        return Fail($"'{own[i]}' looks like an argument for the script; put it after --: sinew serve {file} -- {own[i]}");
                    }

                    file = own[i];
                    break;
            }
        }

        if (file is null)
        {
            file = Program.ProjectEntry(out string? problem);
            if (file is null)
            {
                return Fail(problem!);
            }
        }

        if (!File.Exists(file))
        {
            return Fail($"file not found: {file}");
        }

        file = Path.GetFullPath(file);
        string display = Path.GetRelativePath(Directory.GetCurrentDirectory(), file).Replace('\\', '/');
        var page = new Page();
        page.Update(Render(file, display, environment, scriptArguments));

        TcpListener listener;
        try
        {
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
        }
        catch (SocketException ex)
        {
            return Fail($"cannot serve on port {port}: {ex.Message}; pick another with --port");
        }

        string url = $"http://localhost:{port}/";
        Console.Error.WriteLine($"sinew serve {display} at {url} · Ctrl+C stops");
        if (open)
        {
            OpenBrowser(url);
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        var server = Task.Run(() => Serve(listener, page, stop.Token));
        var folder = Path.GetDirectoryName(file)!;
        var seen = Fingerprint(folder, file);
        while (!stop.Token.WaitHandle.WaitOne(Tick))
        {
            var now = Fingerprint(folder, file);
            if (now == seen)
            {
                continue;
            }

            Thread.Sleep(Tick); // let an editor or exporter finish writing
            string time = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            page.Update(Render(file, display, environment, scriptArguments));
            Console.Error.WriteLine($"{time} changed: ran {display} again{(page.Failed ? " (it stopped with an error; the page shows it)" : "")}");
            seen = Fingerprint(folder, file); // after the run, so files the script saves do not count as changes
        }

        listener.Stop();
        server.Wait(TimeSpan.FromSeconds(1));
        return 0;
    }

    /// <summary>The page the browser sees, and a version number that changes with every run.</summary>
    private sealed class Page
    {
        private readonly Lock _lock = new();
        private string _html = "";
        private int _version;

        public bool Failed { get; private set; }

        public void Update((string Html, bool Failed) result)
        {
            lock (_lock)
            {
                _html = result.Html;
                Failed = result.Failed;
                _version++;
            }
        }

        public (string Html, int Version) Current
        {
            get
            {
                lock (_lock)
                {
                    return (_html, _version);
                }
            }
        }
    }

    /// <summary>Runs the script in a fresh engine and turns what it showed into an HTML page, or an error page.</summary>
    internal static (string Html, bool Failed) Render(string file, string display, string? environment, IReadOnlyList<string> arguments)
    {
        string title = Path.GetFileNameWithoutExtension(file);
        string html;
        bool failed;
        try
        {
            using var engine = SinewEngine.Create(new SinewOptions
            {
                Environment = environment,
                Notes = TextWriter.Null,
                Arguments = arguments,
            });
            var result = engine.RunAsReport(File.ReadAllText(file), title, display);
            if (result.Error is { } error)
            {
                (html, failed) = (ErrorPage(title, error.Formatted + (result.Output.Length > 0 ? "\n\n" + result.Output : "")), true);
            }
            else if (result.ExitCode is int code && code != 0)
            {
                (html, failed) = (ErrorPage(title, $"{display} called exit({code})"), true);
            }
            else
            {
                (html, failed) = (Encoding.UTF8.GetString(engine.Render(result, OutputFormat.Html)), false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            (html, failed) = (ErrorPage(title, ex.Message), true);
        }

        return (WithReload(html), failed);
    }

    private static string ErrorPage(string title, string message)
    {
        string Esc(string text) => WebUtility.HtmlEncode(text);
        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head><meta charset="utf-8"><title>{Esc(title)}: error</title>
            <style>body{"{"}font-family:system-ui,sans-serif;margin:2rem;{"}"} pre{"{"}background:#fff4f4;border:1px solid #e3b4b4;padding:1rem;overflow:auto;{"}"}</style>
            </head>
            <body>
            <h1>{Esc(title)}</h1>
            <p>The script stopped with an error. Fix it and save: this page reloads by itself.</p>
            <pre>{Esc(message)}</pre>
            </body>
            </html>
            """;
    }

    /// <summary>A small script that asks for the version and reloads when it changes.</summary>
    private static string WithReload(string html)
    {
        const string script = """
            <script>
            (function () {
              var current = null;
              function check() {
                fetch("/__sinew/version", { cache: "no-store" }).then(function (r) { return r.text(); }).then(function (v) {
                  if (current !== null && v !== current) { location.reload(); return; }
                  current = v;
                  setTimeout(check, 700);
                }).catch(function () { setTimeout(check, 2000); });
              }
              check();
            })();
            </script>
            """;
        int end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html + script : html[..end] + script + "\n" + html[end..];
    }

    private static async Task Serve(TcpListener listener, Page page, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => Answer(client, page));
        }
    }

    private static async Task Answer(TcpClient client, Page page)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                stream.ReadTimeout = 5000;
                var request = new StringBuilder();
                var buffer = new byte[4096];
                while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal) && request.Length < 16_384)
                {
                    int n = await stream.ReadAsync(buffer);
                    if (n == 0)
                    {
                        break;
                    }

                    request.Append(Encoding.ASCII.GetString(buffer, 0, n));
                }

                string[] first = request.ToString().Split("\r\n")[0].Split(' ');
                string method = first.Length > 0 ? first[0] : "";
                string path = first.Length > 1 ? first[1].Split('?')[0] : "/";
                var (html, version) = page.Current;
                var (status, type, body) = (method, path) switch
                {
                    ("GET" or "HEAD", "/") => ("200 OK", "text/html; charset=utf-8", html),
                    ("GET" or "HEAD", "/__sinew/version") => ("200 OK", "text/plain; charset=utf-8", version.ToString(CultureInfo.InvariantCulture)),
                    ("GET" or "HEAD", _) => ("404 Not Found", "text/plain; charset=utf-8", "not found"),
                    _ => ("405 Method Not Allowed", "text/plain; charset=utf-8", "only GET"),
                };
                byte[] content = Encoding.UTF8.GetBytes(body);
                string head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {content.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                if (method != "HEAD")
                {
                    await stream.WriteAsync(content);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                // the browser went away
            }
        }
    }

    /// <summary>The sizes and times of the script and the files next to it, so a change anywhere is noticed.</summary>
    private static string Fingerprint(string folder, string file)
    {
        var sb = new StringBuilder();
        void Add(string path)
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                sb.Append(path).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
            }
        }

        Add(file);
        var pending = new Stack<(string Folder, int Depth)>();
        pending.Push((folder, 0));
        int count = 0;
        while (pending.Count > 0 && count < 5000)
        {
            var (current, depth) = pending.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current).Order(StringComparer.Ordinal).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string entry in entries)
            {
                string name = Path.GetFileName(entry);
                if (Directory.Exists(entry))
                {
                    if (depth < 4 && !name.StartsWith('.') && !SkippedFolders.Contains(name))
                    {
                        pending.Push((entry, depth + 1));
                    }
                }
                else if (!name.StartsWith('.') || name.StartsWith(".env", StringComparison.Ordinal))
                {
                    Add(entry);
                    count++;
                }
            }
        }

        return sb.ToString();
    }

    private static void OpenBrowser(string url)
    {
        try
        {
            string command = OperatingSystem.IsWindows() ? "cmd" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
            var start = new ProcessStartInfo(command) { UseShellExecute = false, CreateNoWindow = true };
            if (OperatingSystem.IsWindows())
            {
                start.ArgumentList.Add("/c");
                start.ArgumentList.Add("start");
                start.ArgumentList.Add("");
            }

            start.ArgumentList.Add(url);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine($"note: could not open a browser; open {url} yourself");
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("sinew: " + message);
        return 2;
    }
}
