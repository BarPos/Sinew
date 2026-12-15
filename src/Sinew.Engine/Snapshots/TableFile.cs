using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Snapshots;

/// <summary>
/// Stores the rows of a query as an Arrow IPC file, for snapshots and the query cache, and reads them back.
/// Float columns come back as floats, everything else as <c>read arrow</c> reads it.
/// </summary>
public static class TableFile
{
    public static void Write(TableData data, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var stream = File.Create(temporary))
        using (var writer = new ArrowFileWriter(stream, data.Batch.Schema))
        {
            writer.WriteRecordBatch(data.Batch);
            writer.WriteEnd();
        }

        File.Move(temporary, path, overwrite: true);
    }

    public static TableData Read(string path, string label, TextSpan span)
    {
        var bytes = File.ReadAllBytes(path);
        var (names, columns, rows) = Formats.ArrowSource.Read(bytes, label, span);
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new ArrowFileReader(stream);
        var fields = reader.Schema.FieldsList;
        var fixedColumns = new List<Value[]>(columns.Count);
        for (int c = 0; c < columns.Count; c++)
        {
            if (fields[c].DataType is DoubleType or FloatType)
            {
                // read arrow turns floats into exact decimals; a stored float column stays a float
                fixedColumns.Add([.. columns[c].Select(v => v is NumberValue n ? new FloatValue((double)n.Value) : v)]);
            }
            else
            {
                fixedColumns.Add(columns[c]);
            }
        }

        return TableData.FromColumns(names, fixedColumns, [label], rowCount: rows);
    }
}
