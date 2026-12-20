using System.Globalization;
using System.Text.Json;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli;

/// <summary>sinew snapshots: lists and removes the snapshots that <c>sinew run --snapshot</c> keeps.</summary>
internal static class SnapshotCommands
{
    private const string Usage = "sinew snapshots [list] [--json] | sinew snapshots remove <folder>";

    public static int Snapshots(string[] args)
    {
        bool json = args.Contains("--json");
        args = [.. args.Where(a => a != "--json")];
        switch (args)
        {
            case [] or ["list"]:
                return List(Directory.GetCurrentDirectory(), json, Console.Out);
            case ["remove", var folder]:
                return Remove(folder);
            case ["--help" or "-h"]:
                Console.WriteLine(Usage);
                return 0;
            default:
                Console.Error.WriteLine("usage: " + Usage);
                return 2;
        }
    }

    /// <summary>Writes the snapshots of the project around <paramref name="directory"/>, as a table or as JSON.</summary>
    internal static int List(string directory, bool json, TextWriter output)
    {
        var snapshots = SinewEngine.ListSnapshots(directory);
        string Shown(string path) => Path.GetRelativePath(directory, path).Replace('\\', '/');
        if (json)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteString("folder", SinewEngine.SnapshotsDirectory(directory));
                writer.WriteStartArray("snapshots");
                foreach (var snapshot in snapshots)
                {
                    writer.WriteStartObject();
                    writer.WriteString("directory", snapshot.Directory);
                    writer.WriteString("name", Path.GetFileName(snapshot.Directory));
                    writer.WriteString("script", snapshot.Script);
                    writer.WriteString("takenAt", snapshot.TakenAt.ToString("O", CultureInfo.InvariantCulture));
                    writer.WriteStartArray("arguments");
                    foreach (string argument in snapshot.Arguments)
                    {
                        writer.WriteStringValue(argument);
                    }

                    writer.WriteEndArray();
                    writer.WriteStartArray("files");
                    foreach (string file in snapshot.Files)
                    {
                        writer.WriteStringValue(file);
                    }

                    writer.WriteEndArray();
                    writer.WriteNumber("queries", snapshot.Queries);
                    writer.WriteNumber("pipedInputs", snapshot.PipedInputs);
                    writer.WriteNumber("bytes", snapshot.Bytes);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
            return 0;
        }

        if (snapshots.Count == 0)
        {
            output.WriteLine("No snapshots yet: sinew run --snapshot file.snw keeps one.");
            return 0;
        }

        foreach (var snapshot in snapshots)
        {
            string inputs = $"{snapshot.Files.Count} file{(snapshot.Files.Count == 1 ? "" : "s")}, {snapshot.Queries} quer{(snapshot.Queries == 1 ? "y" : "ies")}";
            output.WriteLine($"{Shown(snapshot.Directory)}  {snapshot.TakenAt.ToLocalTime():yyyy-MM-dd HH:mm}  {snapshot.Script}  {inputs}  {Size(snapshot.Bytes)}");
        }

        return 0;
    }

    private static int Remove(string folder)
    {
        try
        {
            SinewEngine.RemoveSnapshot(folder);
            Console.WriteLine($"Removed the snapshot {folder.Replace('\\', '/')}.");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };
}
