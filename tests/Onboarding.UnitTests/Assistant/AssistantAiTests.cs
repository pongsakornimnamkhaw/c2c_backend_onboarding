using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Assistant;
using Onboarding.Application.Auth;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Assistant;

namespace Onboarding.UnitTests.Assistant;

public class AssistantAiTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastBody = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : null;
            return await handler(request);
        }
    }

    private sealed class FakeAiMatcher(int? result) : IAssistantAiMatcher
    {
        public Task<int?> PickFaqIdAsync(string question, IReadOnlyList<FaqCandidate> faqs, CancellationToken ct = default)
            => Task.FromResult(result);
    }

    [Fact]
    public async Task Matcher_when_disabled_returns_null_without_calling_http()
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var matcher = new OpenAiCompatibleFaqMatcher(
            new HttpClient(handler),
            Options.Create(new AssistantAiOptions { Enabled = false }),
            NullLogger<OpenAiCompatibleFaqMatcher>.Instance);

        var picked = await matcher.PickFaqIdAsync("ขอลาพักร้อนยังไง", [new FaqCandidate(10, "การลาพักร้อน", "ลา")]);

        Assert.Null(picked);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Matcher_parses_valid_faq_id_and_rejects_hallucinated_id()
    {
        var validJson = """{"choices":[{"message":{"content":"{\"faqId\": 10}"}}]}""";
        var handler1 = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(validJson, Encoding.UTF8, "application/json"),
        }));
        var opts = Options.Create(new AssistantAiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://ai.example/v1", Model = "test-model" });
        var matcher1 = new OpenAiCompatibleFaqMatcher(new HttpClient(handler1), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance);

        var picked = await matcher1.PickFaqIdAsync("เบิกค่าเดินทางได้ไหม", [new FaqCandidate(10, "การเบิกค่าเดินทาง", "ค่าเดินทาง")]);
        Assert.Equal(10, picked);
        Assert.NotNull(handler1.LastBody);
        Assert.Contains("การเบิกค่าเดินทาง", handler1.LastBody);

        // AI คืน id ที่ไม่มีในรายการที่ HR เผยแพร่ -> ต้องคืน null
        var badIdJson = """{"choices":[{"message":{"content":"{\"faqId\": 999}"}}]}""";
        var handler2 = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(badIdJson, Encoding.UTF8, "application/json"),
        }));
        var matcher2 = new OpenAiCompatibleFaqMatcher(new HttpClient(handler2), opts, NullLogger<OpenAiCompatibleFaqMatcher>.Instance);

        Assert.Null(await matcher2.PickFaqIdAsync("คำถามอื่น", [new FaqCandidate(10, "การเบิกค่าเดินทาง", "ค่าเดินทาง")]));
    }

    [Fact]
    public async Task Matcher_falls_back_to_null_on_http_error()
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var matcher = new OpenAiCompatibleFaqMatcher(
            new HttpClient(handler),
            Options.Create(new AssistantAiOptions { Enabled = true, ApiKey = "test-key" }),
            NullLogger<OpenAiCompatibleFaqMatcher>.Instance);

        Assert.Null(await matcher.PickFaqIdAsync("ทดสอบ", [new FaqCandidate(1, "Q", "k")]));
    }

    [Fact]
    public async Task AssistantService_uses_ai_when_keyword_misses_and_falls_back_to_unknown_when_ai_off()
    {
        using var scope = new TestDbScope();
        var hrTeam = new Team { Code = "HR", Name = "ฝ่ายบุคคล" };
        scope.Db.Teams.Add(hrTeam);
        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-AI",
            FirstNameTh = "สมหญิง",
            LastNameTh = "ใจงาม",
            PersonalEmail = "somying@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
        };
        scope.Db.NewHires.Add(hire);
        var faq = new FaqEntry
        {
            Question = "การเบิกค่าเดินทางไปปฏิบัติงานนอกสถานที่",
            Answer = "แนบใบเสร็จผ่านระบบ HR ภายใน 7 วันหลังเดินทาง",
            Keywords = "ค่าเดินทาง,เบิกเงิน",
            Team = hrTeam,
            IsPublished = true,
            IsSampleData = true,
        };
        scope.Db.FaqEntries.Add(faq);
        scope.Db.SaveChanges();

        var user = new FakeCurrentUser(hire.PersonalEmail) { NewHireSessionId = hire.Id };
        var identity = new NewHireIdentity(scope.Db, user);

        // คำถามที่ไม่ตรงคำสำคัญตรง ๆ -> ให้ AI ช่วยเลือกได้คำตอบ HR ที่อนุมัติแล้ว
        var withAi = new AssistantService(scope.Db, identity, new FakeAiMatcher(faq.Id));
        var aiRes = await withAi.AskAsync("ไปไซต์งานต่างจังหวัดต้องทำเรื่องจ่ายคืนค่ารถยังไง");
        Assert.Equal("answer", aiRes.Kind);
        Assert.Equal("faq_ai", aiRes.Source);
        Assert.Equal(faq.Answer, aiRes.Text);
        Assert.True(aiRes.IsSampleData);

        // ปิด AI (คืน null) -> fallback กลับพฤติกรรม A3 (ตอบ unknown ไม่เดา)
        var withoutAi = new AssistantService(scope.Db, identity, new FakeAiMatcher(null));
        var fallbackRes = await withoutAi.AskAsync("ไปไซต์งานต่างจังหวัดต้องทำเรื่องจ่ายคืนค่ารถยังไง");
        Assert.Equal("unknown", fallbackRes.Kind);
        Assert.Equal("none", fallbackRes.Source);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":\"[1]\"}}]}")]
    [InlineData("{\"choices\":[{\"message\":{\"content\":5}}]}")]
    public async Task Matcher_falls_back_to_null_on_an_unexpected_response_shape(string body)
    {
        var handler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));
        var matcher = new OpenAiCompatibleFaqMatcher(
            new HttpClient(handler),
            Options.Create(new AssistantAiOptions { Enabled = true }),
            NullLogger<OpenAiCompatibleFaqMatcher>.Instance);

        Assert.Null(await matcher.PickFaqIdAsync("ทดสอบ", [new FaqCandidate(1, "Q", "k")]));
    }
}
