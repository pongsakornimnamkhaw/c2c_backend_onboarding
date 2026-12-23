using Microsoft.EntityFrameworkCore;
using Onboarding.Domain.Common;
using Onboarding.Domain.Enums;
using Onboarding.UnitTests.DevB;

namespace Onboarding.UnitTests.Documents;

public class DocumentReviewServiceTests
{
    private static readonly byte[] Pdf = "%PDF-1.7 demo"u8.ToArray();

    private static async Task<World> ConsentedAsync()
    {
        var w = new World().AsNewHire();
        await w.MagicLinks.AcceptPdpaAsync();
        return w;
    }

    private static Task<int> UploadAsync(World w, byte[] bytes, string name = "card.pdf")
        => w.Documents.UploadAsync(w.Task("DOC_ID_CARD").Id, name, new MemoryStream(bytes));

    [Fact]
    public async Task Upload_accepts_only_pdf_jpg_png_up_to_10_mb()
    {
        using var w = await ConsentedAsync();
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => UploadAsync(w, Pdf, "card.exe"));
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => UploadAsync(w, "MZ not a pdf"u8.ToArray()));
        var big = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(big, 0);
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => UploadAsync(w, big));
        Assert.Empty(w.Storage.Files);
    }

    [Fact]
    public async Task Upload_needs_pdpa_consent_first()
    {
        using var w = new World().AsNewHire();
        await Assert.ThrowsAsync<ConflictException>(() => UploadAsync(w, Pdf));
    }

    [Fact]
    public async Task Rejected_document_is_kept_and_approval_of_the_new_one_finishes_the_task()
    {
        using var w = await ConsentedAsync();
        var first = await UploadAsync(w, Pdf);
        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => w.As(World.Hr).Documents.ReviewAsync(first, false, ""));
        await w.Documents.ReviewAsync(first, false, "ภาพไม่ชัด");

        var second = await UploadAsync(w.AsNewHire(), Pdf);
        await w.As(World.Hr).Documents.ReviewAsync(second, true, null);

        var docs = await w.Db.Documents.OrderBy(d => d.Id).ToListAsync();
        Assert.Equal([DocumentStatus.Rejected, DocumentStatus.Approved], docs.Select(d => d.Status));
        Assert.Equal(PlanTaskStatus.Done, w.Task("DOC_ID_CARD").Status);
        Assert.Equal(2, w.Storage.Files.Count);
    }

    [Fact]
    public async Task T09_download_is_refused_for_another_employee_and_out_of_scope_hr()
    {
        using var w = await ConsentedAsync();
        var id = await UploadAsync(w, Pdf);
        Assert.Contains("minutes=5", (await w.Documents.CreateDownloadUrlAsync(id)).Url.ToString());

        w.User.NewHireSessionId = w.Hire.Id + 99;
        await Assert.ThrowsAsync<ForbiddenException>(() => w.Documents.CreateDownloadUrlAsync(id));

        w.Db.UserRoles.Add(new() { EmployeeEmail = "site.hr@company.test", Role = "HR", ScopeId = "SITE-A" });
        await w.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => w.As("site.hr@company.test").Documents.CreateDownloadUrlAsync(id));
        await Assert.ThrowsAsync<ForbiddenException>(() => w.As(World.Manager).Documents.CreateDownloadUrlAsync(id));
        Assert.NotNull(await w.As(World.Hr).Documents.CreateDownloadUrlAsync(id));
    }
}
