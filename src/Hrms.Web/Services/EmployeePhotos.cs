using Hrms.Core.Entities;
using Hrms.Web.Data;

namespace Hrms.Web.Services;

/// <summary>
/// An employee's profile photo: set by HR on the employee's page, or by the employee themselves on
/// the web portal or in the app. One place, so all three check the file the same way.
/// </summary>
public class EmployeePhotos(HrmsDbContext db, FileStorage storage)
{
    /// <summary>Replaces the photo. Returns an error fit to show, or null when it was saved.</summary>
    public async Task<string?> SetAsync(Employee e, IFormFile? photo)
    {
        if (FileStorage.Validate(photo, imagesOnly: true) is { } problem) return problem;
        var old = e.PhotoPath;
        e.PhotoPath = await storage.SaveAsync(e.CompanyId, "photos", photo!);
        await db.SaveChangesAsync();
        storage.Delete(old); // only once the new one is in, so a failed save never leaves no photo
        return null;
    }

    public async Task RemoveAsync(Employee e)
    {
        if (e.PhotoPath is not { } old) return;
        e.PhotoPath = null;
        await db.SaveChangesAsync();
        storage.Delete(old);
    }
}
