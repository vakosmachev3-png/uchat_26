using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UChat.Protocol.Contracts;
using UChat.Protocol.Routing;
using UChat.Server.Auth;
using UChat.Server.Contracts;
using UChat.Server.Storage;

namespace UChat.Server.Controllers;

[ApiController]
public sealed class AttachmentsController(
    ICurrentUser currentUser,
    IFileStorageService fileStorage) : ControllerBase
{
    [HttpPost(ApiRoutes.Attachments)]
    [DisableRequestSizeLimit]
    public async Task<IActionResult> UploadAsync(
        IFormFile? file,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        if (file is null)
        {
            return ApiErrorResults.BadRequest(
                "validation_error",
                "A file is required.");
        }

        await using var stream = file.OpenReadStream();
        var result = await fileStorage.SaveAttachmentAsync(
            userId,
            stream,
            file.FileName,
            file.ContentType,
            file.Length,
            ct);

        if (!result.Succeeded || result.Attachment is null)
        {
            if (result.ErrorCode == "user_not_found")
            {
                return ApiErrorResults.Unauthorized(
                    "unauthorized",
                    result.ErrorMessage ?? "Authenticated account no longer exists.");
            }

            return ApiErrorResults.BadRequest(
                result.ErrorCode ?? "invalid_file",
                result.ErrorMessage ?? "Invalid attachment file.");
        }

        var downloadUrl = ApiRoutes.Attachment(result.Attachment.Id);
        var previewUrl = result.Attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            ? downloadUrl
            : null;

        var dto = new AttachmentDto(
            result.Attachment.Id,
            result.Attachment.FileName,
            result.Attachment.ContentType,
            result.Attachment.SizeBytes,
            downloadUrl,
            previewUrl,
            result.Sha256);

        return StatusCode(StatusCodes.Status201Created, dto);
    }

    [HttpGet($"{ApiRoutes.Attachments}/{{id:guid}}")]
    public async Task<IActionResult> DownloadAsync(
        Guid id,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var download = await fileStorage.OpenAttachmentAsync(id, userId, ct);
        if (download is null)
        {
            return ApiErrorResults.NotFound(
                "attachment_not_found",
                "Attachment was not found.");
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(download.Content, download.Attachment.ContentType, download.Attachment.FileName);
    }

    [HttpDelete($"{ApiRoutes.Attachments}/{{id:guid}}")]
    public async Task<IActionResult> DeleteAsync(
        Guid id,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiErrorResults.Unauthorized(
                "unauthorized",
                "A valid Bearer token is required.");
        }

        var deleted = await fileStorage.DeleteAttachmentAsync(id, userId, ct);
        if (!deleted)
        {
            return ApiErrorResults.NotFound(
                "attachment_not_found",
                "Attachment was not found.");
        }

        return NoContent();
    }
}
