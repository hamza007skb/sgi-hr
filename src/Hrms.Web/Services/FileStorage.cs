namespace Hrms.Web.Services;

/// <summary>
/// Stores uploaded files outside wwwroot, partitioned by company. Files are only ever served
/// through controller actions that load the owning row first, so the tenant filter applies.
/// </summary>
public class FileStorage
{
    public const long MaxBytes = 10 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".doc", ".docx", ".xls", ".xlsx", ".txt"
    };

    public static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private readonly string _root;

    public FileStorage(IConfiguration config, IWebHostEnvironment env)
    {
        // Never default to a folder inside the app: the content root is the bin/publish folder,
        // which a clean build or a deployment replaces wholesale, taking every upload with it.
        var configured = config["Storage:Root"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException("Storage:Root is not set. Point it at a folder outside the application, and back it up with the database.");
            configured = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hrms", "storage");
        }
        _root = Path.GetFullPath(configured);
        Directory.CreateDirectory(_root);
    }

    /// <summary>Returns an error message, or null when the upload is acceptable.</summary>
    public static string? Validate(IFormFile? file, bool imagesOnly = false)
    {
        if (file is null || file.Length == 0) return "Choose a file to upload.";
        if (file.Length > MaxBytes) return $"Files must be {MaxBytes / 1024 / 1024} MB or smaller.";
        var ext = Path.GetExtension(file.FileName);
        if (imagesOnly ? !ImageExtensions.Contains(ext) : !AllowedExtensions.Contains(ext))
            return imagesOnly ? "Photos must be JPG, PNG or WEBP." : $"Files of type '{ext}' are not accepted.";
        if (imagesOnly && !LooksLikeImage(file)) return "That file isn't a JPG, PNG or WEBP picture.";
        return null;
    }

    /// <summary>The first bytes match the name: a renamed file isn't served as a picture.</summary>
    private static bool LooksLikeImage(IFormFile file)
    {
        var head = new byte[12];
        using (var s = file.OpenReadStream())
        {
            var read = 0;
            while (read < head.Length && s.Read(head, read, head.Length - read) is var n and > 0) read += n;
            if (read < head.Length) return false;
        }
        return Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF,
            ".png" => head.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".webp" => head.AsSpan(0, 4).SequenceEqual("RIFF"u8) && head.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }

    public async Task<string> SaveAsync(int companyId, string folder, IFormFile file, CancellationToken ct = default)
    {
        var relative = Path.Combine(companyId.ToString(), folder, $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName).ToLowerInvariant()}");
        var full = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var stream = File.Create(full);
        await file.CopyToAsync(stream, ct);
        return relative.Replace('\\', '/');
    }

    public async Task<string> SaveBytesAsync(int companyId, string folder, string extension, byte[] content, CancellationToken ct = default)
    {
        var relative = Path.Combine(companyId.ToString(), folder, $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}");
        var full = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, content, ct);
        return relative.Replace('\\', '/');
    }

    public Stream? Open(string relativePath)
    {
        var full = Resolve(relativePath);
        return File.Exists(full) ? File.OpenRead(full) : null;
    }

    public void Delete(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return;
        var full = Resolve(relativePath);
        if (File.Exists(full)) File.Delete(full);
    }

    private string Resolve(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(_root, relativePath));
        if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Storage path escapes the storage root.");
        return full;
    }
}
