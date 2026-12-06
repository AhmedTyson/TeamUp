// Date: 2026-12-06
// Purpose: Persists validated student profile portraits in SQL Server StoredImage rows (via IImageService) so avatars survive MonsterASP.NET WebDeploy redeploys without external S3 storage (PDF-19).

using TeamUp.Application.Common.Interfaces;
using TeamUp.Application.Services;

namespace TeamUp.Api.Services;

public sealed class LocalProfilePhotoStorage(IImageService imageService) : IProfilePhotoStorage
{
    public async Task<string> SaveProfilePhotoAsync(
        int studentId,
        Stream content,
        long contentLength,
        CancellationToken ct = default)
    {
        var saved = await imageService.SaveImageAsync(studentId, content, contentLength, ct);
        return saved.Url;
    }
}
