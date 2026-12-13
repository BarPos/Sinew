using BarPos.Sinew.Runtime;

namespace Sinew.Cli.Updates;

/// <summary>
/// Once a day, asks GitHub for the latest release. While a newer one exists, every run starts with a
/// one-line notice on standard error. The check never stops sinew from running: any failure is ignored.
/// </summary>
internal static class UpdateCheck
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>The daily check waits this long for GitHub, so being offline costs at most this once a day.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public static void ShowNoticeIfNewer(string? command)
    {
        try
        {
            if (!IsEnabled(command) || !ReleaseVersion.TryParse(SinewEngine.Version, out var current) || current.IsDevelopment
                || UpdateState.DefaultPath is not { } path)
            {
                return;
            }

            var state = Refresh(path, DateTimeOffset.UtcNow, () =>
            {
                using var client = GitHubReleases.CreateClient(Timeout);
                return GitHubReleases.GetLatestAsync(client).GetAwaiter().GetResult()?.Version;
            });

            if (state.Latest is { } latest && latest.IsNewerThan(current))
            {
                WriteNotice(Console.Error, current, latest);
            }
        }
#pragma warning disable CA1031 // The check is a courtesy: no failure in it may stop the command.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>
    /// Returns the saved state, first asking <paramref name="fetchLatest"/> when the last check is a day old.
    /// A failed check still counts as a check, so an offline computer is not slowed down on every run.
    /// </summary>
    public static UpdateState Refresh(string path, DateTimeOffset now, Func<ReleaseVersion?> fetchLatest)
    {
        var saved = UpdateState.Load(path);
        if (saved is not null && now - saved.CheckedAt < Interval && saved.CheckedAt <= now)
        {
            return saved;
        }

        ReleaseVersion? latest = saved?.Latest;
        try
        {
            latest = fetchLatest() ?? latest;
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        var state = new UpdateState(now, latest);
        try
        {
            state.Save(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return state;
    }

    public static void Record(ReleaseVersion latest)
    {
        try
        {
            if (UpdateState.DefaultPath is { } path)
            {
                new UpdateState(DateTimeOffset.UtcNow, latest).Save(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The check runs only for a person at a terminal: not when standard error is redirected, not in CI,
    /// not when SINEW_NO_UPDATE_CHECK is set, and not for 'sinew update', which checks anyway.
    /// </summary>
    private static bool IsEnabled(string? command)
    {
        if (command == "update" || Console.IsErrorRedirected)
        {
            return false;
        }

        return !IsSet("SINEW_NO_UPDATE_CHECK") && !IsSet("CI");
    }

    private static bool IsSet(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
        && !value.Equals("0", StringComparison.Ordinal)
        && !value.Equals("false", StringComparison.OrdinalIgnoreCase);

    public static void WriteNotice(TextWriter writer, ReleaseVersion current, ReleaseVersion latest)
    {
        bool color = writer == Console.Error && !IsSet("NO_COLOR");
        if (color)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
        }

        writer.WriteLine($"A new version of Sinew is available: {latest} (you have {current}).");
        writer.WriteLine("Run 'sinew update' to install it.");
        if (color)
        {
            Console.ResetColor();
        }

        writer.WriteLine();
    }
}
