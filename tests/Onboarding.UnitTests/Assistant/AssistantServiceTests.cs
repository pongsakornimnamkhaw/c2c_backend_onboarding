using FluentValidation;
using Onboarding.Application.Assistant;
using Onboarding.Application.Auth;
using Onboarding.Domain.Entities;
using Onboarding.Domain.Enums;

namespace Onboarding.UnitTests.Assistant;

public class AssistantServiceTests
{
    private static (TestDbScope Scope, AssistantService Service, Team ItTeam, Team HrTeam) Setup()
    {
        var scope = new TestDbScope();
        var itTeam = new Team { Code = "IT", Name = "ฝ่ายไอที" };
        var hrTeam = new Team { Code = "HR", Name = "ฝ่ายบุคคล" };
        scope.Db.Teams.AddRange(itTeam, hrTeam);

        var template = new OnboardingTemplate { Name = "แม่แบบพนักงานประจำ", EmploymentType = EmploymentType.Permanent, Version = 1, IsActive = true };
        scope.Db.OnboardingTemplates.Add(template);
        scope.Db.SaveChanges();

        var hire = new NewHire
        {
            ManpowerEmployeeId = "EMP-001",
            FirstNameTh = "สมชาย",
            LastNameTh = "ใจดี",
            PersonalEmail = "somchai@personal.test",
            EmploymentType = EmploymentType.Permanent,
            StartDate = new DateOnly(2027, 1, 5),
            Department = "Engineering",
            WorkLocation = "HQ",
        };
        scope.Db.NewHires.Add(hire);
        scope.Db.SaveChanges();

        var plan = new OnboardingPlan
        {
            NewHireId = hire.Id,
            TemplateId = template.Id,
            ScopeId = "HQ",
            Status = PlanStatus.Active,
            Tasks =
            [
                new PlanTask
                {
                    TaskCode = "IT_EMAIL",
                    Title = "เปิดบัญชีอีเมลบริษัท",
                    Stage = OnboardingStage.PreStart,
                    AssigneeType = AssigneeType.Team,
                    AssigneeTeamId = itTeam.Id,
                    DueDate = new DateOnly(2027, 1, 4),
                    Status = PlanTaskStatus.InProgress,
                },
            ],
        };
        scope.Db.OnboardingPlans.Add(plan);

        scope.Db.BenefitRules.Add(new BenefitRule
        {
            Name = "ประกันสุขภาพกลุ่ม",
            EmploymentType = EmploymentType.Permanent,
            EligibleAfterDays = 119,
            Description = "หลังผ่านทดลองงาน",
        });

        scope.Db.FirstDayInfos.Add(new FirstDayInfo
        {
            TemplateId = template.Id,
            WorkLocation = "HQ",
            ArrivalTime = new TimeOnly(8, 30),
            Location = "อาคารศุภาลัย แกรนด์ ทาวเวอร์ ชั้น 10",
            DressCode = "ชุดสุภาพ",
        });

        scope.Db.FaqEntries.AddRange(
            new FaqEntry
            {
                Question = "เข้าอีเมลไม่ได้",
                Answer = "ตรวจสอบชื่อผู้ใช้ @supalai.com และลองรีเซ็ตรหัสผ่านผ่านพอร์ทัล IT",
                Keywords = "อีเมล,email,เข้าอีเมลไม่ได้",
                TeamId = itTeam.Id,
                IsPublished = true,
            },
            new FaqEntry
            {
                Question = "คำถามฉบับร่างที่ยังไม่เผยแพร่",
                Answer = "คำตอบลับ",
                Keywords = "ลับเฉพาะ",
                TeamId = hrTeam.Id,
                IsPublished = false,
            });
        scope.Db.SaveChanges();

        var user = new FakeCurrentUser(hire.PersonalEmail) { NewHireSessionId = hire.Id };
        var identity = new NewHireIdentity(scope.Db, user);
        return (scope, new AssistantService(scope.Db, identity), itTeam, hrTeam);
    }

    [Fact]
    public async Task Ask_email_issue_combines_published_faq_and_real_task_status()
    {
        var (scope, service, itTeam, _) = Setup();
        using var _ = scope;

        var res = await service.AskAsync("เข้าอีเมลไม่ได้ครับ");

        Assert.Equal("answer", res.Kind);
        Assert.Equal("faq+my_plan", res.Source);
        Assert.Equal(itTeam.Id, res.SuggestedTeamId);
        Assert.Contains("รีเซ็ตรหัสผ่าน", res.Text);
        Assert.Contains("เปิดบัญชีอีเมลบริษัท", res.Text);
        Assert.Contains("กำลังดำเนินการ", res.Text);
    }

    [Fact]
    public async Task Ask_benefits_returns_real_eligible_dates()
    {
        var (scope, service, _, hrTeam) = Setup();
        using var _ = scope;

        var res = await service.AskAsync("ประกันสุขภาพเริ่มใช้สิทธิ์ได้เมื่อไหร่");

        Assert.Equal("answer", res.Kind);
        Assert.Equal("benefits", res.Source);
        Assert.Equal(hrTeam.Id, res.SuggestedTeamId);
        Assert.Contains("ประกันสุขภาพกลุ่ม", res.Text);
        Assert.Contains("2027-05-04", res.Text);
    }

    [Fact]
    public async Task Ask_first_day_info_returns_real_schedule_and_location()
    {
        var (scope, service, _, _) = Setup();
        using var _ = scope;

        var res = await service.AskAsync("วันแรกต้องรายงานตัวกี่โมง แต่งกายยังไง");

        Assert.Equal("answer", res.Kind);
        Assert.Equal("first_day_info", res.Source);
        Assert.Contains("08:30", res.Text);
        Assert.Contains("ชุดสุภาพ", res.Text);
    }

    [Fact]
    public async Task Ask_unknown_or_unpublished_topic_returns_unknown_and_never_guesses()
    {
        var (scope, service, _, _) = Setup();
        using var _ = scope;

        var unpublished = await service.AskAsync("เรื่องลับเฉพาะ");
        Assert.Equal("unknown", unpublished.Kind);
        Assert.Equal("none", unpublished.Source);
        Assert.DoesNotContain("คำตอบลับ", unpublished.Text);

        var unknown = await service.AskAsync("ร้านกาแฟแถวนี้ร้านไหนอร่อย");
        Assert.Equal("unknown", unknown.Kind);
        Assert.Equal("none", unknown.Source);
    }

    [Fact]
    public async Task Ask_blank_question_throws_validation_exception()
    {
        var (scope, service, _, _) = Setup();
        using var _ = scope;

        await Assert.ThrowsAsync<ValidationException>(() => service.AskAsync("   "));
    }

    [Fact]
    public async Task Ask_about_a_bank_account_does_not_answer_with_the_email_account_task()
    {
        var (scope, service, _, _) = Setup();
        using var _ = scope;

        var res = await service.AskAsync("เปลี่ยนบัญชีธนาคารรับเงินเดือนยังไง");

        Assert.Equal("unknown", res.Kind);
    }

    [Fact]
    public async Task Unknown_english_word_containing_it_is_not_sent_to_the_it_team()
    {
        var (scope, service, itTeam, hrTeam) = Setup();
        using var _ = scope;

        Assert.Equal(hrTeam.Id, (await service.AskAsync("visit policy")).SuggestedTeamId);
        Assert.Equal(itTeam.Id, (await service.AskAsync("ติดต่อ IT ที่ไหน")).SuggestedTeamId);
    }
}
