namespace eShop.Tests.Shared;

// The confirmation questions of eShop.Mcp, linked into two test projects: the server tests assert that it sends exactly
// these, and the assistant tests assert that the host accepts exactly these.
internal static class CancelQuestions
{
    public const int OrderId = 9002;

    public const string Reason = "customer asked";

    public const string First =
        "Cancel order #9002 of Jane Fox: 3 items, $249.97, status AwaitingValidation? Reason: \"customer asked\"";

    public const string AfterStatusChange =
        "The order status changed from AwaitingValidation to StockConfirmed, so your answer was not applied. "
        + "Cancel order #9002 of Jane Fox: 3 items, $249.97, status StockConfirmed? Reason: \"customer asked\"";
}
