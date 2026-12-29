using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Clinic.Web.Security;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;

namespace Clinic.Web.Features.Ai;

/// <summary>The AI gave no usable answer. The message is shown to the user.</summary>
public sealed class AiUnavailableException(string message) : Exception(message);

/// <summary>Asks an AI service that speaks the OpenAI format, which is Groq unless Ai:Url says otherwise. Off unless Ai:Key is set.
/// Everything sent leaves the clinic, so callers remove what identifies the patient first: see <see cref="AiText.Redact"/>.</summary>
public sealed partial class Assistant(
    HttpClient http, IMemoryCache cache, IConfiguration config, CurrentUser current, IHttpContextAccessor context, AiAllowance allowance, TimeProvider clock, ILogger<Assistant> log)
{
    private const string Groq = "https://api.groq.com/openai/v1/chat/completions";

    /// <summary>Each model has a free allowance of its own, so the second one stands in when the first has run out.</summary>
    private static readonly string[] Models = ["openai/gpt-oss-120b", "openai/gpt-oss-20b"];
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private const string Failed = "The AI is not available right now. Everything else works as usual.";

    public static bool IsEnabled(IConfiguration config) => !string.IsNullOrWhiteSpace(config["Ai:Key"]);

    /// <param name="schema">JSON Schema in the strict form: every field required, and no others allowed.</param>
    public async Task<T> AskAsync<T>(string instructions, string input, string schema, CancellationToken ct) where T : class
    {
        if (!IsEnabled(config)) throw new AiUnavailableException("The AI is not set up here.");

        // The same question gets the same answer for a while, which saves the free allowance. Callers check access before they ask.
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{instructions}\0{schema}\0{input}")));
        if (cache.TryGetValue(key, out T? known)) return known!;

        // Visitors to a demo share one account, so they are told apart by their connection.
        var who = current.IsDemo ? RequestProtection.Network(context.HttpContext?.Connection.RemoteIpAddress) : current.RequiredUserId.ToString();
        if (!allowance.Take(who, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), config.GetValue("Ai:RequestsPerDay", 20)))
            throw new AiUnavailableException("You have used the AI as often as is allowed in one day. Try again tomorrow.");

        foreach (var model in config.GetSection("Ai:Models").Get<string[]>() ?? Models)
        {
            if (await TryAsync<T>(model, instructions, input, schema, ct) is not { } answer) continue;
            cache.Set(key, answer, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(6), Size = 1 });
            return answer;
        }
        throw new AiUnavailableException(Failed);
    }

    private async Task<T?> TryAsync<T>(string model, string instructions, string input, string schema, CancellationToken ct) where T : class
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, config["Ai:Url"] ?? Groq)
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["model"] = model,
                    ["messages"] = new JsonArray(
                        new JsonObject { ["role"] = "system", ["content"] = instructions },
                        new JsonObject { ["role"] = "user", ["content"] = input }),
                    ["temperature"] = 0.2,
                    ["reasoning_effort"] = "low",
                    ["max_completion_tokens"] = 2500,
                    ["response_format"] = new JsonObject
                    {
                        ["type"] = "json_schema",
                        ["json_schema"] = new JsonObject { ["name"] = "answer", ["strict"] = true, ["schema"] = JsonNode.Parse(schema) },
                    },
                }),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config["Ai:Key"]);
            using var response = await http.SendAsync(request, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                Refused(log, model, (int)response.StatusCode);
                return null;
            }
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(limit.Token);
            return JsonSerializer.Deserialize<T>(body?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "null", Strict);
        }
        // Only the kind of failure is logged, because the text could repeat something from the record.
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or ArgumentOutOfRangeException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Broke(log, model, ex.GetType().Name);
            return null;
        }
    }

    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web) { RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true };

    [LoggerMessage(Level = LogLevel.Warning, Message = "The AI model {Model} answered with status {Status}.")]
    private static partial void Refused(ILogger logger, string model, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The AI model {Model} gave no usable answer: {Kind}.")]
    private static partial void Broke(ILogger logger, string model, string kind);
}

/// <summary>How often each person has asked today, so that one cannot use up the free allowance of everyone.</summary>
// ponytail: kept in memory, so a restart starts the count again. Move it to the database if there is ever more than one server.
public sealed class AiAllowance
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, int> _used = [];
    private DateOnly _day;

    public bool Take(string who, DateOnly day, int most)
    {
        lock (_lock)
        {
            if (_day != day)
            {
                _used.Clear();
                _day = day;
            }
            var used = _used.GetValueOrDefault(who);
            if (used >= most) return false;
            _used[who] = used + 1;
            return true;
        }
    }
}

/// <summary>Turns a missing answer into words for the user.</summary>
public sealed class AiProblems : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not AiUnavailableException) return false;
        await Results.Problem(exception.Message, statusCode: StatusCodes.Status503ServiceUnavailable).ExecuteAsync(httpContext);
        return true;
    }
}
