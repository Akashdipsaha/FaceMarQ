using FaceMarq.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace FaceMarq.Platform;

/// <summary>Photos and documents, encrypted, in a folder next to the database.</summary>
public sealed class Files(IConfiguration config)
{
    public const int Largest = 8 * 1024 * 1024;
    public static string Folder(IConfiguration config) => Path.GetFullPath(config["Data"] ?? "data", AppContext.BaseDirectory);
    private string PathOf(Guid id) { var n = id.ToString("N"); return Path.Combine(Folder(config), "files", n[^2..], n); }

    /// <summary>Adds the file. The caller saves the context.</summary>
    public async Task<Guid> Add(Db db, byte[] content, string contentType, string kind, int? employeeId, DateOnly? deleteAfter = null)
    {
        if (content.Length is 0 or > Largest) throw new Problem("The file is empty or larger than 8 MB.");
        var id = Guid.CreateVersion7();
        var path = PathOf(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Vault.Seal((ReadOnlySpan<byte>)content));
        db.StoredFiles.Add(new StoredFile { Id = id, Kind = kind, ContentType = contentType, Size = content.Length, EmployeeId = employeeId, CreatedAt = DateTimeOffset.UtcNow, DeleteAfter = deleteAfter });
        return id;
    }

    /// <summary>Checks that the bytes really are a picture of a kind browsers show safely.</summary>
    public static string PictureType(byte[] b) => b switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => throw new Problem("Please use a JPEG, PNG or WebP picture."),
    };

    public async Task<byte[]?> Read(Guid id) => File.Exists(PathOf(id)) ? Vault.Unseal((ReadOnlySpan<byte>)await File.ReadAllBytesAsync(PathOf(id))) : null;

    public async Task Remove(Db db, IReadOnlyCollection<Guid> ids)
    {
        foreach (var id in ids) File.Delete(PathOf(id));
        await db.StoredFiles.Where(f => ids.Contains(f.Id)).ExecuteDeleteAsync();
    }
}
