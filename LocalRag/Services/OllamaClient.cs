using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalRag.Services;

public class OllamaOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string ChatModel { get; set; } = "llama3.2:3b";
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
}

/// <summary>Talks to the Ollama program running on this PC.</summary>
public class OllamaClient(HttpClient http, OllamaOptions options)
{
    /// <summary>Returns null when everything is ready, otherwise a message saying what to fix.</summary>
    public async Task<string?> GetProblemAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var tags = await http.GetFromJsonAsync<TagsResponse>("api/tags", timeout.Token);
            var installed = tags?.Models.Select(m => m.Name).ToList() ?? [];

            var missing = new[] { options.EmbeddingModel, options.ChatModel }
                .Where(model => !installed.Contains(model) && !installed.Contains(model + ":latest"))
                .Select(model => $"ollama pull {model}")
                .ToList();

            return missing.Count == 0
                ? null
                : "Ollama is running, but a model is missing. In a terminal, run: " + string.Join("  and  ", missing);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return $"Can't reach Ollama at {options.BaseUrl}. Install it from ollama.com and make sure it is running.";
        }
    }

    /// <summary>Turns each text into a vector (a list of numbers that captures its meaning).</summary>
    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts)
    {
        using var response = await http.PostAsJsonAsync("api/embed",
            new { model = options.EmbeddingModel, input = texts });
        await EnsureSuccessAsync(response);

        var result = await response.Content.ReadFromJsonAsync<EmbedResponse>();
        if (result is null || result.Embeddings.Length != texts.Count)
            throw new InvalidOperationException("Ollama returned an unexpected number of embeddings.");
        return result.Embeddings;
    }

    /// <summary>Sends a prompt and yields the answer piece by piece as it is written.</summary>
    public async IAsyncEnumerable<string> ChatAsync(
        string system, string user, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/chat")
        {
            Content = JsonContent.Create(new
            {
                model = options.ChatModel,
                stream = true,
                messages = new[]
                {
                    new { role = "system", content = system },
                    new { role = "user", content = user }
                },
                options = new { temperature = 0.1, num_ctx = 4096 }
            })
        };

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        await EnsureSuccessAsync(response);

        // Ollama streams one JSON object per line.
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var part = JsonSerializer.Deserialize<ChatPart>(line, JsonSerializerOptions.Web);
            if (part?.Error is { } error) throw new InvalidOperationException("Ollama: " + error);
            if (!string.IsNullOrEmpty(part?.Message?.Content)) yield return part.Message.Content;
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Ollama returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private record TagsResponse([property: JsonPropertyName("models")] List<ModelInfo> Models);
    private record ModelInfo(string Name);
    private record EmbedResponse(float[][] Embeddings);
    private record ChatPart(ChatMessage? Message, string? Error);
    private record ChatMessage(string? Content);
}
