using Hatch.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Hatch.Api.Modules.Hatch;

/// <summary>
/// Answers an upload the server cut off for its size with
/// <see cref="AttachmentLimit.TooLarge"/>, so a file far over the limit is told
/// what a file just over it is told.
/// </summary>
/// <remarks>
/// <para>A resource filter, because it has to run after the caller is let in and
/// after <see cref="RequestSizeLimitAttribute"/> has set the limit, and before
/// model binding reads the form and answers in the framework's own words.</para>
///
/// <para>Any other failed read is left for model binding: the request keeps the
/// failure, and binding answers it with a 400. Uncaught here it would be a
/// 500.</para>
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RefuseOversizeUploadAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (request.HasFormContentType)
        {
            try
            {
                await request.ReadFormAsync(context.HttpContext.RequestAborted);
            }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                context.Result = new BadRequestObjectResult(AttachmentLimit.TooLarge);
                return;
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                // Model binding meets the same failure and answers it.
            }
        }

        await next();
    }
}
