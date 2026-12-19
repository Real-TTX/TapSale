namespace TapSale.Services;

/// <summary>The bytes of the pictures: a file per picture, named by its id, in the folder the host gives (<see cref="ISaleHost.FilesDirectory"/>). What a picture is says its content, not its name.</summary>
public sealed class PictureStore(ISaleHost host, ILogger<PictureStore> logger)
{
    private string Folder => Path.Combine(host.FilesDirectory, "pictures");

    private string FileOf(Guid id) => Path.Combine(Folder, id.ToString("N"));

    /// <summary>The type of a picture by its first bytes; null when it is none of PNG, JPEG, GIF and WebP.</summary>
    public static string? TypeOf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        return bytes.Length >= 12 && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? "image/webp" : null;
    }

    /// <summary>Writes a picture whole: first beside its place, then moved there.</summary>
    public async Task WriteAsync(Guid id, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        var temp = FileOf(id) + ".part";
        await using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await file.WriteAsync(bytes, ct);
        }

        File.Move(temp, FileOf(id), overwrite: true);
    }

    public Stream? OpenRead(Guid id)
    {
        try
        {
            return new FileStream(FileOf(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Removes the files of pictures whose rows are gone; one that cannot be removed now is only logged.</summary>
    public void Delete(IEnumerable<Guid> ids)
    {
        foreach (var id in ids)
        {
            try
            {
                File.Delete(FileOf(id));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The picture {Picture} could not be removed.", id);
            }
        }
    }

    /// <summary>Removes files no row names any more (a write that was broken off) when they are older than a day; answers how many.</summary>
    public async Task<int> CleanUpAsync(Func<IReadOnlyCollection<Guid>, Task<HashSet<Guid>>> known, DateTime now)
    {
        if (!Directory.Exists(Folder))
        {
            return 0;
        }

        var old = new DirectoryInfo(Folder).EnumerateFiles().Where(f => f.LastWriteTimeUtc < now.AddDays(-1)).ToList();
        var named = old.Select(f => (File: f, Id: Guid.TryParseExact(f.Name, "N", out var id) ? id : (Guid?)null)).ToList();
        var there = await known([.. named.Where(n => n.Id is not null).Select(n => n.Id!.Value)]);
        var gone = named.Where(n => n.Id is not { } id || !there.Contains(id)).Select(n => n.File).ToList();
        foreach (var file in gone)
        {
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "The file {File} could not be removed.", file.Name);
            }
        }

        return gone.Count;
    }

    public bool CanWrite()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var probe = Path.Combine(Folder, ".probe");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
