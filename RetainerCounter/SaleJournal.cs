using System.Globalization;
using System.Text.Json;

namespace RetainerCounter;

internal sealed class SaleJournal(string directory)
{
    public void Append(DateTimeOffset time, Guid id, Line line, string action)
    {
        time = time.ToUniversalTime();
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
        var data = JsonSerializer.SerializeToUtf8Bytes(new { time, transaction = id, action, line.Cid, line.Item, line.Price });
        using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        if (stream.Length != 0)
        {
            stream.Seek(-1, SeekOrigin.End);
            // Isolate a truncated record left by an interrupted write without rewriting the day.
            if (stream.ReadByte() != '\n') stream.WriteByte((byte)'\n');
        }
        stream.Write(data);
        stream.WriteByte((byte)'\n');
        stream.Flush(true);
    }
}
