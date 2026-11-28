using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace SignalTriage.Core;

public sealed class OpenAiCompatibleChatClient(HttpClient httpClient, string endpoint, string apiKey, string model) : IChatClient
{
    public void Dispose() => httpClient.Dispose();

    public ChatClientMetadata Metadata => new("signaltriage-openai-compatible", new Uri(endpoint));

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/chat/completions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        var payload = new { model, messages = messages.Select(m => new { role = m.Role.Value, content = m.Text }).ToArray() };
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(body);
        var text = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        var chatResponse = new ChatResponse(new ChatMessage(ChatRole.Assistant, text ?? string.Empty))
        {
            ModelId = json.RootElement.TryGetProperty("model", out var responseModel)
                ? responseModel.GetString() : model
        };
        if (json.RootElement.TryGetProperty("usage", out var usage))
        {
            chatResponse.Usage = new UsageDetails
            {
                InputTokenCount = GetTokenCount(usage, "prompt_tokens"),
                OutputTokenCount = GetTokenCount(usage, "completion_tokens"),
                TotalTokenCount = GetTokenCount(usage, "total_tokens")
            };
        }
        return chatResponse;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        yield return new ChatResponseUpdate(ChatRole.Assistant, response.Text);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    private static int? GetTokenCount(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) ? count : null;
}
