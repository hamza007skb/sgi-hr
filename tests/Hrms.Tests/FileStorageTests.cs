using Hrms.Web.Services;
using Microsoft.AspNetCore.Http;

namespace Hrms.Tests;

/// <summary>Profile photos: employees upload their own now, so a picture has to really be one.</summary>
public class FileStorageTests
{
    private static IFormFile File(string name, params byte[] content) =>
        new FormFile(new MemoryStream(content), 0, content.Length, "photo", name);

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49];
    private static readonly byte[] Webp = [.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBPVP8 "u8];

    [Theory]
    [InlineData("me.jpg")]
    [InlineData("ME.JPEG")]
    public void A_jpeg_is_accepted(string name) => Assert.Null(FileStorage.Validate(File(name, Jpeg), imagesOnly: true));

    [Fact]
    public void Png_and_webp_are_accepted()
    {
        Assert.Null(FileStorage.Validate(File("me.png", Png), imagesOnly: true));
        Assert.Null(FileStorage.Validate(File("me.webp", Webp), imagesOnly: true));
    }

    [Fact]
    public void A_renamed_file_is_refused()
    {
        var page = "<html><script>alert(1)</script></html>"u8.ToArray();
        Assert.Equal("That file isn't a JPG, PNG or WEBP picture.", FileStorage.Validate(File("me.jpg", page), imagesOnly: true));
        Assert.Equal("That file isn't a JPG, PNG or WEBP picture.", FileStorage.Validate(File("me.png", Jpeg), imagesOnly: true));
        Assert.Equal("That file isn't a JPG, PNG or WEBP picture.", FileStorage.Validate(File("me.jpg", 0xFF, 0xD8), imagesOnly: true));
    }

    [Fact]
    public void Other_types_and_empty_files_are_refused_with_a_reason()
    {
        Assert.Equal("Photos must be JPG, PNG or WEBP.", FileStorage.Validate(File("me.heic", Jpeg), imagesOnly: true));
        Assert.Equal("Choose a file to upload.", FileStorage.Validate(File("me.jpg"), imagesOnly: true));
        Assert.Equal("Choose a file to upload.", FileStorage.Validate(null, imagesOnly: true));
    }

    [Fact]
    public void Documents_are_not_held_to_the_picture_check() =>
        Assert.Null(FileStorage.Validate(File("letter.pdf", "%PDF-1.7"u8.ToArray())));
}
