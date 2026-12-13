using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VocabulaLab.Translation;

/// <summary>The services the Lab can translate with.</summary>
public enum Provider
{
    /// <summary>The Anthropic Messages API.</summary>
    Anthropic,
    /// <summary>The OpenAI Chat Completions API.</summary>
    OpenAi,
    /// <summary>A service that takes OpenAI's Chat Completions requests at an address of its own (Mistral, Ollama, LM Studio).</summary>
    OpenAiCompatible,
}

/// <summary>
/// A model's reply: its text, the model name the response gave, the input and output tokens, why it stopped (as the
/// service says it), and for OpenAI the system fingerprint.
/// </summary>
public sealed record ModelReply(string Text, string? Model, int InputTokens, int OutputTokens, string? StopReason, string? Fingerprint = null);

/// <summary>A request the service refused or kept failing, with a sentence saying why.</summary>
public sealed class ModelException(string message, bool fatal) : Exception(message)
{
    /// <summary>Retrying won't help (a key or a model refused): the run stops.</summary>
    public bool Fatal { get; } = fatal;
}

/// <summary>
/// Sends one system prompt and one user message to a model over HTTP and returns its reply.  Rate limits, an
/// overloaded service, server errors and dropped connections are retried with a growing delay (or the service's
/// retry-after); other errors are not.  The key is held here only, and never written anywhere.
/// </summary>
public abstract class ModelClient(HttpClient http, string model, Func<int, TimeSpan?, TimeSpan>? delay = null)
{
    /// <summary>How many times a request is tried before it fails.</summary>
    public const int Attempts = 5;

    protected HttpClient Http { get; } = http;
    protected string Model { get; } = model;
    private readonly Func<int, TimeSpan?, TimeSpan> _delay = delay ?? Backoff;

    /// <summary>The wait before attempt n + 1: the service's retry-after when it gave one (up to a minute), otherwise 2, 4, 8, 16 seconds.</summary>
    public static TimeSpan Backoff(int attempt, TimeSpan? retryAfter) =>
        retryAfter is { } r ? TimeSpan.FromSeconds(Math.Min(60, Math.Max(1, r.TotalSeconds))) : TimeSpan.FromSeconds(Math.Pow(2, attempt));

    public async Task<ModelReply> Send(string system, string user, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = Request(system, user);
            HttpResponseMessage response;
            try
            {
                response = await Http.SendAsync(request, cancel).ConfigureAwait(false);
            }
            catch (HttpRequestException) when (attempt < Attempts)
            {
                await Task.Delay(_delay(attempt, null), cancel).ConfigureAwait(false);
                continue;
            }
            catch (HttpRequestException ex)
            {
                throw new ModelException($"The service at {Http.BaseAddress} couldn't be reached ({ex.Message}).", fatal: true);
            }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested && attempt < Attempts)
            {
                await Task.Delay(_delay(attempt, null), cancel).ConfigureAwait(false);
                continue;
            }
            catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModelException($"The service at {Http.BaseAddress} didn't answer in time.", fatal: false);
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return Read(body);
                var status = (int)response.StatusCode;
                var retryable = status is 408 or 409 or 429 or 529 || status >= 500;
                if (retryable && attempt < Attempts)
                {
                    await Task.Delay(_delay(attempt, RetryAfter(response)), cancel).ConfigureAwait(false);
                    continue;
                }
                throw new ModelException(Refusal(response.StatusCode, body), fatal: !retryable);
            }
        }
    }

    /// <summary>The request for one exchange, built for the service.</summary>
    protected abstract HttpRequestMessage Request(string system, string user);

    /// <summary>The reply read from a successful response's body.</summary>
    protected abstract ModelReply Read(string body);

    private string Refusal(HttpStatusCode status, string body)
    {
        var message = ErrorMessage(body);
        var code = (int)status;
        var what = code switch
        {
            401 => "The service refused the key: check the key in the Lab's MCP server entry in vocabula",
            403 => "The key isn't allowed to use this model or service",
            404 => $"The service has no model '{Model}', or the address is wrong",
            429 => "The service is still limiting requests after retries (or a spending limit was reached)",
            _ => $"The service answered {code} {status}",
        };
        return message is null ? $"{what}." : $"{what} ({message}).";
    }

    /// <summary>The error's message from a JSON error body, as Anthropic and OpenAI both write it.</summary>
    private static string? ErrorMessage(string body)
    {
        try
        {
            return JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta) return delta;
        if (response.Headers.RetryAfter?.Date is { } date) return date - DateTimeOffset.UtcNow;
        return null;
    }

    protected static StringContent Json(JsonObject body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    protected static int Int(JsonNode? node) => node is null ? 0 : node.GetValue<int>();

    /// <summary>A client for the provider, at its default address unless another is given.</summary>
    public static ModelClient For(Provider provider, string model, Uri address, string? key, double? temperature, int? seed,
        HttpMessageHandler? handler = null, Func<int, TimeSpan?, TimeSpan>? delay = null)
    {
        var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.BaseAddress = address;
        http.Timeout = TimeSpan.FromMinutes(10);
        return provider == Provider.Anthropic
            ? new AnthropicClient(http, model, key!, delay)
            : new OpenAiClient(http, model, key, temperature, seed, delay);
    }
}

/// <summary>
/// The Anthropic Messages API (<c>POST v1/messages</c>, API version 2026-10-21), which takes no temperature or seed.
/// Thinking and effort are left at the model's defaults.
/// </summary>
public sealed class AnthropicClient(HttpClient http, string model, string key, Func<int, TimeSpan?, TimeSpan>? delay = null)
    : ModelClient(http, model, delay)
{
    public static readonly Uri DefaultAddress = new("https://api.anthropic.com/");
    public const string ApiVersion = "2026-10-21";
    public const int MaxTokens = 16000;

    protected override HttpRequestMessage Request(string system, string user)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["max_tokens"] = MaxTokens,
            ["system"] = system,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        var request = new HttpRequestMessage(HttpMethod.Post, "v1/messages") { Content = Json(body) };
        request.Headers.Add("x-api-key", key);
        request.Headers.Add("anthropic-version", ApiVersion);
        return request;
    }

    protected override ModelReply Read(string body)
    {
        var json = JsonNode.Parse(body)!;
        var text = new StringBuilder();
        foreach (var block in json["content"]?.AsArray() ?? [])
            if (block?["type"]?.GetValue<string>() == "text") text.Append(block["text"]?.GetValue<string>());
        return new ModelReply(text.ToString(), json["model"]?.GetValue<string>(), Int(json["usage"]?["input_tokens"]),
            Int(json["usage"]?["output_tokens"]), json["stop_reason"]?.GetValue<string>());
    }
}

/// <summary>
/// The OpenAI Chat Completions API (<c>POST chat/completions</c> under the address, which ends in /v1/), and services
/// that take its requests.  The temperature and seed are sent only when given; without a key there is no
/// Authorization header (a local service).
/// </summary>
public sealed class OpenAiClient(HttpClient http, string model, string? key, double? temperature, int? seed,
    Func<int, TimeSpan?, TimeSpan>? delay = null) : ModelClient(http, model, delay)
{
    public static readonly Uri DefaultAddress = new("https://api.openai.com/v1/");

    protected override HttpRequestMessage Request(string system, string user)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = user }),
        };
        if (temperature is { } t) body["temperature"] = t;
        if (seed is { } s) body["seed"] = s;
        var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions") { Content = Json(body) };
        if (!string.IsNullOrEmpty(key)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    protected override ModelReply Read(string body)
    {
        var json = JsonNode.Parse(body)!;
        var choice = json["choices"]?.AsArray().FirstOrDefault();
        return new ModelReply(choice?["message"]?["content"]?.GetValue<string>() ?? "", json["model"]?.GetValue<string>(),
            Int(json["usage"]?["prompt_tokens"]), Int(json["usage"]?["completion_tokens"]),
            choice?["finish_reason"]?.GetValue<string>(), json["system_fingerprint"]?.GetValue<string>());
    }
}

/// <summary>Reads a provider's name as the tool takes it.</summary>
public static class Providers
{
    public static Provider? Parse(string name) => name.Trim().ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", "") switch
    {
        "anthropic" or "claude" => Provider.Anthropic,
        "openai" => Provider.OpenAi,
        "openaicompatible" or "compatible" => Provider.OpenAiCompatible,
        _ => null,
    };

    public static string Name(Provider p) => p switch
    {
        Provider.Anthropic => "anthropic",
        Provider.OpenAi => "openai",
        _ => "openai_compatible",
    };

    /// <summary>The environment variable the key is read from unless another is named; none for a compatible service.</summary>
    public static string? DefaultKeyVariable(Provider p) => p switch
    {
        Provider.Anthropic => "ANTHROPIC_API_KEY",
        Provider.OpenAi => "OPENAI_API_KEY",
        _ => null,
    };
}
