using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProjectManagement.Services.AI.Dto
{
    internal sealed class ChatCompletionRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; }

        [JsonPropertyName("temperature")]
        public double? Temperature { get; set; }

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }

        [JsonPropertyName("reasoning_effort")]
        public string ReasoningEffort { get; set; }

        [JsonPropertyName("enable_thinking")]
        public bool? EnableThinking { get; set; }

        [JsonPropertyName("response_format")]
        public ResponseFormat ResponseFormat { get; set; }

        [JsonPropertyName("messages")]
        public ChatMessage[] Messages { get; set; }
    }

    internal sealed class ChatMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; }

        [JsonPropertyName("content")]
        public string Content { get; set; }
    }

    internal sealed class ResponseFormat
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }
    }

    internal sealed class ChatCompletionResponse
    {
        [JsonPropertyName("choices")]
        public ChatCompletionChoice[] Choices { get; set; }

        [JsonPropertyName("error")]
        public JsonElement Error { get; set; }
    }

    internal sealed class ChatCompletionChoice
    {
        [JsonPropertyName("message")]
        public ChatCompletionMessage Message { get; set; }

        [JsonPropertyName("delta")]
        public ChatCompletionMessage Delta { get; set; }

        [JsonPropertyName("finish_reason")]
        public string FinishReason { get; set; }
    }

    internal sealed class ChatCompletionMessage
    {
        [JsonPropertyName("content")]
        public string Content { get; set; }

        [JsonPropertyName("reasoning_content")]
        public string ReasoningContent { get; set; }

        [JsonPropertyName("reasoning")]
        public string Reasoning { get; set; }
    }
}
