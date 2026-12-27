using FluentValidation;
using FluentValidation.Results;

namespace Onboarding.Application.Common;

/// <summary>ข้อมูลขาเข้าผิด → ValidationException ที่ ErrorHandling แปลงเป็น 400</summary>
public static class Invalid
{
    public static ValidationException Field(string field, string message)
        => new([new ValidationFailure(field, message)]);
}
