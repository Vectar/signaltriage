using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SignalTriage.Core;

public sealed record PromptDefinition(
    string Id,
    string Version,
    string Name,
    string Description,
    string InputContractVersion,
    string OutputContractVersion,
    string Content)
{
    public string Hash => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Content)))[..16];
}

public sealed class PromptRegistry
{
    private readonly IReadOnlyDictionary<string, PromptDefinition> prompts;

    public PromptRegistry(string? directory = null)
    {
        directory ??= FindPromptDirectory();
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Prompt directory was not found: {directory}");

        var loaded = Directory.EnumerateFiles(directory, "*.json")
            .Select(path => JsonSerializer.Deserialize<PromptDefinition>(
                File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web)))
            .Where(prompt => prompt is not null)
            .Cast<PromptDefinition>()
            .ToArray();
        if (loaded.Length == 0)
            throw new InvalidOperationException($"No prompt definitions were found in {directory}.");
        prompts = loaded.ToDictionary(prompt => prompt.Id, StringComparer.Ordinal);
    }

    private static string FindPromptDirectory()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "prompts"),
            Path.Combine(Directory.GetCurrentDirectory(), "prompts"),
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "prompts")
        };
        return candidates.Select(Path.GetFullPath).FirstOrDefault(Directory.Exists)
            ?? candidates[0];
    }

    public PromptDefinition Get(string id) =>
        prompts.TryGetValue(id, out var prompt)
            ? prompt
            : throw new ArgumentException($"Unknown prompt version '{id}'.", nameof(id));
}
