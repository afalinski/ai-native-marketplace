using Microsoft.Extensions.AI;
using ModelContextProtocol;

namespace eShop.Assistant.Policy;

/// <summary>
/// Stands in for a tool the policy knows but the server did not list, so that a call to it still passes
/// through <see cref="PolicyFunction"/>. The McpException text reaches the model as a failed result.
/// </summary>
public sealed class UnavailableFunction(string name)
    : DelegatingAIFunction(AIFunctionFactory.Create(string () => throw new McpException($"{name} is not available"), name));
