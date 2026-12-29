namespace Onboarding.Infrastructure.Assistant;

/// <summary>ตั้งค่า AI สำหรับเลือกคำตอบจาก FAQ (รองรับ OpenAI / Gemini OpenAI-compat / Groq / OpenRouter / Ollama)</summary>
public sealed class AssistantAiOptions
{
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-4o-mini";
    public int TimeoutSeconds { get; set; } = 8;
}
