namespace eShop.Assistant.Policy;

/// <summary>Role claim and role values. Identity.API issues them; eShop.Mcp and Ordering.API check the same ones.</summary>
public static class RoleNames
{
    public const string ClaimType = "role";
    public const string Support = "support";

    /// <summary>Everyone without the support role. It is not a claim value in Identity.</summary>
    public const string Customer = "customer";
}

/// <summary>The "decision" of a tool_call event. The UI reads these values.</summary>
public static class ToolDecisions
{
    public const string Allowed = "allowed";
    public const string Approved = "approved";
    public const string Denied = "denied";
}

/// <summary>The "layer" of a denied tool_call event: what stopped the call.</summary>
public static class DenialLayers
{
    public const string Host = "host";
    public const string Approval = "approval";
}
