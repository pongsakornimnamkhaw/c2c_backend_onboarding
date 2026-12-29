using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Onboarding.Application.Abstractions;
using Onboarding.Application.Assistant;
using Onboarding.Application.Auth;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;
using Onboarding.Infrastructure.Assistant;

namespace Onboarding.UnitTests.Assistant;

public class AssistantPrivacyTests
{
    [Theory]
    [InlineData("โทรหาผม 0812345678 ได้ไหม", "โทรหาผม [เบอร์โทร] ได้ไหม")]
    [InlineData("เบอร์081-234-5678ครับ", "เบอร์[เบอร์โทร]ครับ")]
    [InlineData("เบอร์ 08-1234-5678", "เบอร์ [เบอร์โทร]")]
    [InlineData("เบอร์ 081 234 5678 กับ 089 876 5432", "เบอร์ [เบอร์โทร] กับ [เบอร์โทร]")]
    [InlineData("เบอร์ +66 81 234 5678", "เบอร์ [เบอร์โทร]")]
    [InlineData("เบอร์ +66812345678", "เบอร์ [เบอร์โทร]")]
    [InlineData("เบอร์ 66812345678", "เบอร์ [เบอร์โทร]")]
    [InlineData("เบอร์ ๐๘๑-๒๓๔-๕๖๗๘", "เบอร์ [เบอร์โทร]")]
    [InlineData("เบอร์บ้าน 02-123-4567", "เบอร์บ้าน [เบอร์โทร]")]
    [InlineData("เมลsomeone.test@example.comใช้ไม่ได้", "เมล[อีเมล]ใช้ไม่ได้")]
    [InlineData("เมล someone @ example.co.th", "เมล [อีเมล]")]
    [InlineData("เลขบัตร 1234567890123", "เลขบัตร [เลขบัตรประชาชน]")]
    [InlineData("เลขบัตร 1-2345-67890-12-3", "เลขบัตร [เลขบัตรประชาชน]")]
    [InlineData("เลขบัตร ๑๒๓๔๕๖๗๘๙๐๑๒๓", "เลขบัตร [เลขบัตรประชาชน]")]
    [InlineData("บัญชี 123-4-56789-0", "บัญชี [เลขบัญชี]")]
    [InlineData("รหัส MP-1A2B3C ค่ะ", "รหัส [รหัสพนักงาน] ค่ะ")]
    [InlineData("รหัส emp-000123", "รหัส [รหัสพนักงาน]")]
    [InlineData("รหัส DEMO-0001", "รหัส [รหัสพนักงาน]")]
    public void Personal_data_is_masked(string question, string expected)
        => Assert.Equal(expected, AiQuestionRedactor.Redact(question));

    [Theory]
    [InlineData("ใบสั่งซื้อเลขที่ 4500012345 ถึงหรือยัง")]
    [InlineData("ใบสั่งซื้อ PO-2027-000123")]
    [InlineData("เริ่มงานวันที่ 08-12-2570 08.30 น.")]
    [InlineData("เริ่มงานวันที่ 2027-01-05 08:30")]
    [InlineData("เริ่มงานวันที่ 05/01/2570")]
    [InlineData("ทำงาน 08.30-17.30 น. หรือ 09.00-18.00 น.")]
    [InlineData("ลาได้ 6 วัน จาก 119 วันไหม")]
    [InlineData("ห้อง 0412 ชั้น 4")]
    [InlineData("เบิกค่าเดินทาง 1,250.50 บาท")]
    [InlineData("employee handbook อยู่ไหน")]
    public void Ordinary_numbers_are_not_masked(string question)
        => Assert.Equal(question, AiQuestionRedactor.Redact(question));

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"choices":[{"message":{"content":"{\"faqId\": 1}"}}]}""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    public async Task Matcher_sends_only_the_masked_question_and_never_logs_it(HttpStatusCode status, string response)
    {
        var handler = new RecordingHandler(status, response);
        var logger = new RecordingLogger();
        var matcher = new OpenAiCompatibleFaqMatcher(
            new HttpClient(handler),
            Options.Create(new AssistantAiOptions { Enabled = true, ApiKey = "test-key", BaseUrl = "https://ai.example/v1", Model = "m" }),
            logger);

        await matcher.PickFaqIdAsync("ขอเบิกค่ารถ โทร 0812345678 เมล someone@example.com", [new FaqCandidate(1, "Q", "k")]);

        Assert.Contains("ขอเบิกค่ารถ", handler.Body);
        Assert.Contains("[เบอร์โทร]", handler.Body);
        Assert.DoesNotContain("0812345678", handler.Body);
        Assert.DoesNotContain("someone@example.com", handler.Body);
        Assert.DoesNotContain("ขอเบิกค่ารถ", logger.Text);
        Assert.DoesNotContain("0812345678", logger.Text);
    }

    [Theory]
    [InlineData("สมหญิงขอเบิกค่ารถยังไง", false)]
    [InlineData("ดิฉันนามสกุล ใจ งาม เบิกค่ารถยังไง", false)]
    [InlineData("I am SOMYING, how to claim a taxi", false)]
    [InlineData("รหัส X77 เบิกค่ารถยังไง", false)]
    [InlineData("Somyingly เบิกค่ารถยังไง", true)]
    [InlineData("เบิกค่ารถยังไง", true)]
    public async Task Question_naming_the_asker_is_never_given_to_the_ai(string question, bool asksAi)
    {
        using var scope = new TestDbScope();
        var (service, ai) = Setup(scope);

        var res = await service.AskAsync(question);

        Assert.Equal(asksAi ? 1 : 0, ai.Calls);
        Assert.Equal(asksAi ? "faq_ai" : "none", res.Source);
        Assert.Equal(asksAi ? "answer" : "unknown", res.Kind);
    }

    [Theory]
    [InlineData("เข้า email ไม่ได้ จำ pass ไม่ได้แล้วอะ")]
    [InlineData("ตังค์เข้าบัญชีวันที่เท่าไหร่")]
    [InlineData("เงินโอนเข้าบัญชีตอนไหน")]
    [InlineData("โรงอาหารเปิดกี่โมง")]
    public async Task Broad_keywords_no_longer_answer_an_unrelated_question(string question)
    {
        using var scope = new TestDbScope();
        var (service, ai) = Setup(scope);

        Assert.Equal("faq_ai", (await service.AskAsync(question)).Source);
        Assert.Equal(1, ai.Calls);
    }

    [Theory]
    [InlineData("บัญชีของฉันเปิดหรือยัง", "my_plan")]
    [InlineData("อีเมลบริษัทได้เมื่อไหร่", "my_plan")]
    [InlineData("email บริษัทพร้อมหรือยัง", "my_plan")]
    [InlineData("สถานะงานของฉัน", "my_plan")]
    [InlineData("วันแรกต้องมากี่โมง", "first_day_info")]
    [InlineData("เริ่มงานกี่โมง", "first_day_info")]
    [InlineData("ต้องไปถึงกี่โมง", "first_day_info")]
    public async Task Real_status_and_first_day_questions_still_answer_from_real_data(string question, string source)
    {
        using var scope = new TestDbScope();
        var (service, ai) = Setup(scope);

        Assert.Equal(source, (await service.AskAsync(question)).Source);
        Assert.Equal(0, ai.Calls);
    }

    [Theory]
    [InlineData("อีเมลบริษัทเปิดให้หรือยัง", "เปิดบัญชีอีเมลบริษัท")]
    [InlineData("บัญชีของฉันเปิดหรือยัง", "เปิดบัญชีอีเมลบริษัท")]
    [InlineData("โน้ตบุ๊กได้เมื่อไหร่", "รับโน้ตบุ๊กและอุปกรณ์")]
    [InlineData("ตอนนี้มีงานค้างอะไรบ้าง", "เปิดบัญชีอีเมลบริษัท", "รับโน้ตบุ๊กและอุปกรณ์", "อัปโหลดสมุดบัญชี")]
    public async Task Ask_status_question_lists_only_the_related_tasks(string question, params string[] expected)
    {
        using var scope = new TestDbScope();
        var (service, _) = Setup(scope);
        var plan = scope.Db.OnboardingPlans.Single();
        plan.Tasks.Add(new PlanTask { TaskCode = "DOC_BANK_BOOK", Title = "อัปโหลดสมุดบัญชี", AssigneeType = AssigneeType.NewHire, DueDate = new DateOnly(2027, 1, 4) });
        plan.Tasks.Add(new PlanTask { TaskCode = "IT_NOTEBOOK", Title = "รับโน้ตบุ๊กและอุปกรณ์", AssigneeType = AssigneeType.NewHire, DueDate = new DateOnly(2027, 1, 4) });
        scope.Db.SaveChanges();

        var res = await service.AskAsync(question);

        Assert.Equal("my_plan", res.Source);
        Assert.Equal(expected.Order(), plan.Tasks.Select(t => t.Title).Where(res.Text.Contains).Order());
    }

    [Theory]
    [InlineData("ส่งสมุดบัญชีที่ไหน")]
    [InlineData("เงินเดือนเข้าบัญชีวันไหน")]
    public async Task Ask_bank_question_does_not_list_account_tasks(string question)
    {
        using var scope = new TestDbScope();
        var (service, _) = Setup(scope);
        scope.Db.OnboardingPlans.Single().Tasks.Add(
            new PlanTask { TaskCode = "DOC_BANK_BOOK", Title = "อัปโหลดสมุดบัญชี", AssigneeType = AssigneeType.NewHire, DueDate = new DateOnly(2027, 1, 4) });
        scope.Db.SaveChanges();

        Assert.Equal("faq_ai", (await service.AskAsync(question)).Source);
    }

    private static (AssistantService Service, RecordingAi Ai) Setup(TestDbScope scope)
    {
        var team = new Team { Code = "HR", Name = "ฝ่ายบุคคล" };
        var template = new OnboardingTemplate { Name = "ทดสอบ", EmploymentType = EmploymentType.Permanent };
        var hire = new NewHire
        {
            ManpowerEmployeeId = "X77",
            FirstNameTh = "สมหญิง",
            LastNameTh = "ใจงาม",
            FirstNameEn = "Somying",
            LastNameEn = "Jaingam",
            PersonalEmail = "somying@example.com",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
        };
        var faq = new FaqEntry { Question = "การเบิกค่าเดินทาง", Answer = "แนบใบเสร็จ", Keywords = "ค่าเดินทาง", Team = team, IsPublished = true };
        scope.Db.AddRange(team, template, hire, faq);
        scope.Db.SaveChanges();
        scope.Db.Add(new FirstDayInfo { TemplateId = template.Id, ArrivalTime = new TimeOnly(8, 30) });
        scope.Db.Add(new OnboardingPlan
        {
            NewHireId = hire.Id,
            TemplateId = template.Id,
            Status = PlanStatus.Active,
            Tasks = [new PlanTask { TaskCode = "IT_EMAIL", Title = "เปิดบัญชีอีเมลบริษัท", AssigneeType = AssigneeType.Team, AssigneeTeamId = team.Id, DueDate = new DateOnly(2027, 1, 4) }],
        });
        scope.Db.SaveChanges();

        var ai = new RecordingAi(faq.Id);
        var user = new FakeCurrentUser(hire.PersonalEmail) { NewHireSessionId = hire.Id };
        return (new AssistantService(scope.Db, new NewHireIdentity(scope.Db, user), ai), ai);
    }

    private sealed class RecordingAi(int faqId) : IAssistantAiMatcher
    {
        public int Calls { get; private set; }

        public Task<int?> PickFaqIdAsync(string question, IReadOnlyList<FaqCandidate> faqs, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<int?>(faqId);
        }
    }

    private sealed class RecordingHandler(HttpStatusCode status, string response) : HttpMessageHandler
    {
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class RecordingLogger : ILogger<OpenAiCompatibleFaqMatcher>
    {
        public string Text { get; private set; } = "";
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Text += formatter(state, exception) + exception;
    }
}
