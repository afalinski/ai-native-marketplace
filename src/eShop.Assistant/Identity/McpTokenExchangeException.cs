namespace eShop.Assistant.Identity;

/// <summary>The token exchange with Identity.API failed. The message never holds a token value.</summary>
public sealed class McpTokenExchangeException(string message, Exception? inner = null) : Exception(message, inner);
