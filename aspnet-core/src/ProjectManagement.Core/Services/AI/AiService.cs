using Abp.Dependency;
using Abp.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ProjectManagement.Services.AI.Dto;
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectManagement.Services.AI
{
    public sealed class AiService : IAiService, ITransientDependency
    {
        private static readonly string[] FallbackModels = { "gemini-4-hydrogen", "deepseek-v4-pro" };
        private const int DefaultStreamIdleTimeoutSeconds = 6000;
        private const int MaxLoggedBodyLength = 2000;

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            IgnoreNullValues = true
        };

        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AiService> _logger;

        public AiService(
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<AiService> logger)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        }

        public Task<string> GenerateAsync(
            string instructions,
            string inputText,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return GenerateCoreAsync(instructions, inputText, new ResponseFormat { Type = "json_object" }, cancellationToken);
        }

        public Task<string> GenerateTextAsync(
            string instructions,
            string inputText,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return GenerateCoreAsync(instructions, inputText, null, cancellationToken);
        }

        private async Task<string> GenerateCoreAsync(
            string instructions,
            string inputText,
            ResponseFormat responseFormat,
            CancellationToken cancellationToken)
        {
            var options = _configuration.GetSection("AiService").Get<AiServiceOptions>() ?? new AiServiceOptions();
            var payload = new ChatCompletionRequest
            {
                Model = options.Model,
                Temperature = options.Temperature,
                Stream = options.Stream,
                ReasoningEffort = string.IsNullOrWhiteSpace(options.ReasoningEffort) ? null : options.ReasoningEffort.Trim(),
                EnableThinking = options.EnableThinking,
                ResponseFormat = responseFormat,
                Messages = new[]
                {
                    new ChatMessage { Role = "system", Content = instructions },
                    new ChatMessage { Role = "user", Content = inputText }
                }
            };

            return await SendWithFallbackAsync(options, payload, cancellationToken);
        }

        private async Task<string> SendWithFallbackAsync(
            AiServiceOptions options,
            ChatCompletionRequest payload,
            CancellationToken cancellationToken)
        {
            var maxAttempts = Math.Max(1, options.MaxAttemptsPerModel);
            var models = new[] { payload.Model }
                .Concat(FallbackModels)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct(StringComparer.OrdinalIgnoreCase);

            foreach (var model in models)
            {
                payload.Model = model;
                for (var attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    var result = await SendRequestAsync(options, payload, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(result.Content))
                    {
                        if (result.FinishReason == "length")
                            _logger.LogWarning("LLM model {Model} stopped at the output token limit; the content may be cut off.", model);
                        return result.Content.Trim();
                    }

                    // A reasoning length above zero with finish_reason "stop" means the provider ended the
                    // request while the model was still reasoning, before it wrote any content.
                    _logger.LogWarning(
                        "LLM model {Model} returned no content on attempt {Attempt}/{MaxAttempts}: {Reason} (finish_reason: {FinishReason}, reasoning chars: {ReasoningLength}).",
                        model, attempt, maxAttempts, result.Error ?? "empty content", result.FinishReason ?? "none", result.ReasoningLength);

                    if (result.HttpFailed)
                        break;
                }
            }

            _logger.LogError("No LLM model returned content.");
            throw new UserFriendlyException("Failed to get a response from AI. Please try again.");
        }

        private async Task<CompletionResult> SendRequestAsync(
            AiServiceOptions options,
            ChatCompletionRequest payload,
            CancellationToken cancellationToken)
        {
            var endpoint = $"{options.BaseAddress?.TrimEnd('/')}/v1/chat/completions";
            var idleTimeout = TimeSpan.FromSeconds(options.StreamIdleTimeoutSeconds > 0
                ? options.StreamIdleTimeoutSeconds
                : DefaultStreamIdleTimeoutSeconds);

            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Token);
                request.Content = new StringContent(
                    JsonSerializer.Serialize(payload, JsonOptions),
                    Encoding.UTF8,
                    "application/json");

                // A non-streamed answer arrives all at once, so only a streamed request has an idle limit.
                if (payload.Stream)
                    timeoutCts.CancelAfter(idleTimeout);

                try
                {
                    _logger.LogInformation("Sending request to LLM model {Model} (stream: {Stream})...", payload.Model, payload.Stream);
                    using (var response = await _httpClient.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        timeoutCts.Token))
                    // Reading the body does not observe the token on this framework: disposing the response unblocks it.
                    using (timeoutCts.Token.Register(() => response.Dispose()))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            _logger.LogError(
                                "LLM provider returned HTTP {StatusCode} for model {Model}: {Body}",
                                (int)response.StatusCode, payload.Model, await ReadErrorBodyAsync(response));
                            return CompletionResult.Failed($"HTTP {(int)response.StatusCode}", httpFailed: true);
                        }

                        if (response.Content == null || response.StatusCode == HttpStatusCode.NoContent)
                            return CompletionResult.Failed("no response body");

                        var mediaType = response.Content.Headers.ContentType?.MediaType;
                        if (string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
                            return await ReadEventStreamAsync(response, timeoutCts, idleTimeout, payload.Model);

                        // Also covers a provider that ignores stream=true and answers in one body.
                        return ParseCompletion(await response.Content.ReadAsStringAsync(), payload.Model);
                    }
                }
                catch (Exception ex) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException("The AI request was cancelled.", ex, cancellationToken);
                }
                catch (Exception) when (timeoutCts.IsCancellationRequested)
                {
                    return CompletionResult.Failed($"no data for {idleTimeout.TotalSeconds}s, request aborted");
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is IOException || ex is ObjectDisposedException)
                {
                    _logger.LogError(ex, "LLM request to model {Model} failed.", payload.Model);
                    return CompletionResult.Failed("connection error");
                }
            }
        }

        private async Task<CompletionResult> ReadEventStreamAsync(
            HttpResponseMessage response,
            CancellationTokenSource idleCts,
            TimeSpan idleTimeout,
            string model)
        {
            var content = new StringBuilder();
            var reasoningLength = 0;
            string finishReason = null;
            var done = false;

            using (var stream = await response.Content.ReadAsStreamAsync())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                string line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    idleCts.CancelAfter(idleTimeout);

                    if (!line.StartsWith("data:", StringComparison.Ordinal))
                        continue;

                    var data = line.Substring("data:".Length).Trim();
                    if (data.Length == 0)
                        continue;
                    if (data == "[DONE]")
                    {
                        done = true;
                        break;
                    }

                    ChatCompletionResponse chunk;
                    try
                    {
                        chunk = JsonSerializer.Deserialize<ChatCompletionResponse>(data, JsonOptions);
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "Skipped an unreadable stream chunk from LLM model {Model}.", model);
                        continue;
                    }

                    if (HasError(chunk))
                    {
                        _logger.LogError("LLM model {Model} sent an error in the stream: {Error}", model, Truncate(chunk.Error.GetRawText()));
                        return CompletionResult.Failed("error in stream", reasoningLength: reasoningLength);
                    }

                    var choice = chunk?.Choices?.FirstOrDefault();
                    if (choice == null)
                        continue;

                    content.Append(choice.Delta?.Content);
                    reasoningLength += ReasoningLengthOf(choice.Delta);
                    if (!string.IsNullOrEmpty(choice.FinishReason))
                        finishReason = choice.FinishReason;
                }
            }

            // Without [DONE] or a finish_reason the stream was cut, and partial JSON is useless to the caller.
            if (!done && finishReason == null)
                return CompletionResult.Failed("stream ended before completion", reasoningLength: reasoningLength);

            return new CompletionResult
            {
                Content = content.ToString(),
                FinishReason = finishReason,
                ReasoningLength = reasoningLength
            };
        }

        private CompletionResult ParseCompletion(string body, string model)
        {
            if (string.IsNullOrWhiteSpace(body))
                return CompletionResult.Failed("empty response body");

            try
            {
                var completion = JsonSerializer.Deserialize<ChatCompletionResponse>(body, JsonOptions);
                if (HasError(completion))
                {
                    _logger.LogError("LLM model {Model} returned an error: {Error}", model, Truncate(completion.Error.GetRawText()));
                    return CompletionResult.Failed("error in response");
                }

                var choice = completion?.Choices?.FirstOrDefault();
                return new CompletionResult
                {
                    Content = choice?.Message?.Content,
                    FinishReason = choice?.FinishReason,
                    ReasoningLength = ReasoningLengthOf(choice?.Message)
                };
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to parse the response of LLM model {Model}: {Body}", model, Truncate(body));
                return CompletionResult.Failed("unreadable response body");
            }
        }

        private static async Task<string> ReadErrorBodyAsync(HttpResponseMessage response)
        {
            try
            {
                return response.Content == null ? null : Truncate(await response.Content.ReadAsStringAsync());
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool HasError(ChatCompletionResponse response)
        {
            return response != null
                && response.Error.ValueKind != JsonValueKind.Undefined
                && response.Error.ValueKind != JsonValueKind.Null;
        }

        private static int ReasoningLengthOf(ChatCompletionMessage message)
        {
            return (message?.ReasoningContent ?? message?.Reasoning)?.Length ?? 0;
        }

        private static string Truncate(string value)
        {
            return value != null && value.Length > MaxLoggedBodyLength
                ? value.Substring(0, MaxLoggedBodyLength) + "..."
                : value;
        }

        private sealed class CompletionResult
        {
            public string Content { get; set; }
            public string FinishReason { get; set; }
            public int ReasoningLength { get; set; }
            public string Error { get; set; }
            public bool HttpFailed { get; set; }

            public static CompletionResult Failed(string error, bool httpFailed = false, int reasoningLength = 0)
            {
                return new CompletionResult { Error = error, HttpFailed = httpFailed, ReasoningLength = reasoningLength };
            }
        }
    }
}
