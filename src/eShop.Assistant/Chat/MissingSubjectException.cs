namespace eShop.Assistant.Chat;

/// <summary>The caller's token carries no subject claim, so no conversation can be assigned to a user.</summary>
public sealed class MissingSubjectException() : Exception("The user has no subject claim.");
