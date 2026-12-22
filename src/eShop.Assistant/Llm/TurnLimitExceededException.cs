namespace eShop.Assistant.Llm;

/// <summary>A user message used up its model-call or token budget. <see cref="Limit"/> is "model_calls" or "tokens".</summary>
public sealed class TurnLimitExceededException(string limit) : Exception($"Turn limit exceeded: {limit}")
{
    public string Limit { get; } = limit;
}
