using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using StudentEscrow.Application.Ai;
using StudentEscrow.Application.Common;

namespace StudentEscrow.Infrastructure.Ai;

// Google Gemini over its REST API (generateContent). No SDK: one POST with the key in a header, never in the URL, so it stays out of logs.
// Prompts and answers are never logged.
public sealed class GeminiClient(HttpClient http, AiSettings settings, ILogger<GeminiClient> logger) : IAiClient
{
    public async Task<string> GenerateJsonAsync(string system, string prompt, CancellationToken ct)
    {
        if (!settings.Ready) throw new ApplicationError("AI_DISABLED", "Tính năng AI chưa bật hoặc chưa có khoá API.", 503);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{settings.Endpoint.TrimEnd('/')}/models/{Uri.EscapeDataString(settings.Model)}:generateContent");
        request.Headers.Add("x-goog-api-key", settings.ApiKey);
        request.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = system } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
            generationConfig = new { responseMimeType = "application/json", temperature = 0.2, maxOutputTokens = 2048 }
        });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 5, 120)));
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, timeout.Token); }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Gemini request failed: {Type}", exception.GetType().Name);
            throw new ApplicationError("AI_UNAVAILABLE", "Không kết nối được dịch vụ AI. Kiểm tra mạng rồi thử lại; các chức năng khác vẫn dùng bình thường.", 503);
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new ApplicationError("AI_QUOTA", "Đã hết hạn mức miễn phí của dịch vụ AI. Thử lại sau.", 429);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Gemini answered {Status}", (int)response.StatusCode);
                throw new ApplicationError("AI_UNAVAILABLE", response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest
                    ? "Dịch vụ AI từ chối yêu cầu. Kiểm tra khoá API và tên mô hình trong cấu hình." : "Dịch vụ AI đang lỗi. Thử lại sau.", 503);
            }
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            return Answer(document.RootElement) ?? throw new ApplicationError("AI_BAD_RESPONSE", "AI không trả lời (có thể bị bộ lọc an toàn chặn). Thử lại sau.", 502);
        }
    }

    // candidates[0].content.parts[*].text, joined.
    public static string? Answer(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0) return null;
        var first = candidates[0];
        if (!first.TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array) return null;
        var text = string.Concat(parts.EnumerateArray().Where(part => part.TryGetProperty("text", out _)).Select(part => part.GetProperty("text").GetString()));
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
