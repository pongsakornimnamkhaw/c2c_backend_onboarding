using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Onboarding.Domain.Common;

namespace Onboarding.Api.Middleware;

/// <summary>แปลง exception เป็น RFC 7807 ProblemDetails (400 / 403 / 404 / 409 / 422 / 500) โดยไม่หลุด StackTrace</summary>
public sealed class ErrorHandling(RequestDelegate next, ILogger<ErrorHandling> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ValidationException ex)
        {
            var errors = ex.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new ValidationProblemDetails(errors)
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "ข้อมูลที่ส่งมาไม่ถูกต้อง",
            });
        }
        catch (BadHttpRequestException ex)
        {
            // body/query ผิดรูปแบบ (Development ตั้งให้ minimal API โยน exception)
            await WriteProblemAsync(context, ex.StatusCode, "ข้อมูลที่ส่งมาไม่ถูกต้อง", "รูปแบบข้อมูลของคำขอไม่ถูกต้อง");
        }
        catch (ForbiddenException ex)
        {
            await WriteProblemAsync(context, StatusCodes.Status403Forbidden, "ไม่มีสิทธิ์เข้าถึง", ex.Message);
        }
        catch (NotFoundException ex)
        {
            await WriteProblemAsync(context, StatusCodes.Status404NotFound, "ไม่พบข้อมูล", ex.Message);
        }
        catch (ConflictException ex)
        {
            await WriteProblemAsync(context, StatusCodes.Status409Conflict, "สถานะข้อมูลขัดแย้งกัน", ex.Message);
        }
        catch (DomainException ex)
        {
            await WriteProblemAsync(context, StatusCodes.Status422UnprocessableEntity, "ไม่สามารถดำเนินการตามกติกาธุรกิจได้", ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            await WriteProblemAsync(context, StatusCodes.Status500InternalServerError, "เกิดข้อผิดพลาดภายในระบบ", "ไม่สามารถดำเนินการได้ในขณะนี้ กรุณาลองใหม่อีกครั้ง");
        }
    }

    private static Task WriteProblemAsync(HttpContext context, int status, string title, string detail)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
        });
    }
}
