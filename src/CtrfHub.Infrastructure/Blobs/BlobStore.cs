using System.IO.Compression;

namespace CtrfHub.Infrastructure.Blobs;

/// <summary>Stores original report documents. Local disk today; S3/MinIO can be added behind the same interface.</summary>
public interface IBlobStore
{
    Task PutAsync(string key, ReadOnlyMemory<byte> content, CancellationToken ct = default);

    /// <summary>Opens the stored bytes exactly as they were put, or null if missing.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);

    Task DeleteAsync(string key, CancellationToken ct = default);
}

public sealed class BlobStoreOptions
{
    /// <summary>Root folder for the file system store.</summary>
    public string Path { get; set; } = "data/blobs";
}

/// <summary>Keeps each document gzip-compressed on disk; reads return the original bytes.</summary>
public sealed class FileSystemBlobStore(BlobStoreOptions options) : IBlobStore
{
    private readonly string _root = System.IO.Path.GetFullPath(options.Path);

    public async Task PutAsync(string key, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        await using (var file = File.Create(temp))
        await using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
            await gzip.WriteAsync(content, ct);
        File.Move(temp, path, overwrite: true);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var path = Resolve(key);
        if (!File.Exists(path)) return Task.FromResult<Stream?>(null);
        Stream stream = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        return Task.FromResult<Stream?>(stream);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = Resolve(key);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(_root, key + ".gz"));
        if (!full.StartsWith(_root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Invalid blob key.", nameof(key));
        return full;
    }
}
