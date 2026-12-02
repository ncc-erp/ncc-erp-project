namespace ProjectManagement.Services.AI
{
    public sealed class AiServiceOptions
    {
        public string BaseAddress { get; set; }
        public string Token { get; set; }
        public string Model { get; set; }
        public double? Temperature { get; set; }
        public bool Stream { get; set; } = true;
        public string ReasoningEffort { get; set; }
        public bool? EnableThinking { get; set; }
        public int StreamIdleTimeoutSeconds { get; set; } = 6000;
        public int MaxAttemptsPerModel { get; set; } = 2;
    }
}
