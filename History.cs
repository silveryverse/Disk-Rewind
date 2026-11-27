namespace DiskRewind;

internal readonly record struct Change(string Path, long Bytes);
internal sealed record Report(DateTimeOffset? Since, long FreeChange, long TrackedGrowth,
    int Unreadable, Change[] Files, Change[] Folders);

internal sealed class History(string directory, string? excludedDirectory = null)
{
    private const int Format = 1;
    private const int ResultLimit = 100;
    private readonly string _latest = Path.Combine(directory, "latest.dat");
    private readonly string _previous = Path.Combine(directory, "previous.dat");
    private readonly string _temporary = Path.Combine(directory, "scan.tmp");

    public Report Read()
    {
        var current = Load(_latest);
        return current is null
            ? new Report(null, 0, 0, 0, [], [])
            : Compare(Load(_previous), current);
    }

    public Report Scan(string root)
    {
        var previous = Load(_latest);
        var current = Scanner.Scan(root, excludedDirectory ?? directory);
        var report = Compare(previous, current);
        Directory.CreateDirectory(directory);
        Save(current);
        if (previous is null)
            File.Move(_temporary, _latest, overwrite: true);
        else
            File.Replace(_temporary, _latest, _previous);
        return report;
    }

    private static Report Compare(Snapshot? previous, Snapshot current)
    {
        if (previous is null)
            return new Report(null, 0, 0, current.Unreadable, [], []);

        var files = new PriorityQueue<(Snapshot Snapshot, FileEntry Entry), long>();
        var folders = new Dictionary<string, long>(StringComparer.Ordinal);
        long trackedGrowth = 0;
        foreach (var (key, entry) in current.Files)
        {
            previous.Files.TryGetValue(key, out var old);
            Record(current, entry, entry.Bytes - old.Bytes);
        }
        foreach (var (key, entry) in previous.Files)
        {
            if (!current.Files.ContainsKey(key))
                Record(previous, entry, -entry.Bytes);
        }

        return new Report(previous.Time, current.FreeBytes - previous.FreeBytes, trackedGrowth,
            Math.Max(current.Unreadable, previous.Unreadable),
            files.UnorderedItems.OrderByDescending(item => item.Priority)
                .Select(item => new Change(item.Element.Snapshot.PathOf(item.Element.Entry), item.Priority)).ToArray(),
            folders.Where(folder => folder.Value > 0).OrderByDescending(folder => folder.Value)
                .Take(ResultLimit).Select(folder => new Change(folder.Key, folder.Value)).ToArray());

        void Record(Snapshot snapshot, FileEntry entry, long delta)
        {
            if (delta == 0) return;
            trackedGrowth += delta;
            string folder = snapshot.Directories[entry.Directory];
            folders[folder] = folders.GetValueOrDefault(folder) + delta;
            if (delta <= 0) return;
            if (files.Count < ResultLimit) files.Enqueue((snapshot, entry), delta);
            else files.EnqueueDequeue((snapshot, entry), delta);
        }
    }

    private static Snapshot? Load(string path)
    {
        if (!File.Exists(path)) return null;
        using var reader = new BinaryReader(new BufferedStream(File.OpenRead(path), 65536));
        if (reader.ReadInt32() != Format) throw new InvalidDataException("Unknown snapshot format.");
        var time = new DateTimeOffset(reader.ReadInt64(), TimeSpan.Zero);
        long freeBytes = reader.ReadInt64();
        int unreadable = reader.ReadInt32();
        int directoryCount = reader.ReadInt32();
        var directories = new List<string>(directoryCount);
        for (int i = 0; i < directoryCount; i++)
            directories.Add(reader.ReadString());

        int fileCount = reader.ReadInt32();
        var files = new Dictionary<FileKey, FileEntry>(fileCount);
        for (int i = 0; i < fileCount; i++)
        {
            var key = new FileKey(reader.ReadInt64(), reader.ReadInt64());
            files.Add(key, new FileEntry(reader.ReadInt32(), reader.ReadString(), reader.ReadInt64()));
        }
        return new Snapshot(time, freeBytes, unreadable, directories, files);
    }

    private void Save(Snapshot snapshot)
    {
        using var writer = new BinaryWriter(new BufferedStream(File.Create(_temporary), 65536));
        writer.Write(Format);
        writer.Write(snapshot.Time.UtcTicks);
        writer.Write(snapshot.FreeBytes);
        writer.Write(snapshot.Unreadable);
        writer.Write(snapshot.Directories.Count);
        foreach (string path in snapshot.Directories)
            writer.Write(path);

        writer.Write(snapshot.Files.Count);
        foreach (var (key, entry) in snapshot.Files)
        {
            writer.Write(key.Id);
            writer.Write(key.Created);
            writer.Write(entry.Directory);
            writer.Write(entry.Name);
            writer.Write(entry.Bytes);
        }
    }
}
