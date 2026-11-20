namespace eShop.Assistant.Llm;

public static class DemoScripts
{
    public static IReadOnlyList<ScriptedTurn> For(string message)
    {
        if (message.Contains("stuck", StringComparison.OrdinalIgnoreCase))
        {
            return
            [
                ScriptedTurn.Call("find_stuck_orders", new Dictionary<string, object?>()),
                ScriptedTurn.Call("cancel_order", new Dictionary<string, object?>
                {
                    ["order_id"] = 9002,
                    ["reason"] = "stuck for more than 2 hours",
                }),
                ScriptedTurn.Say("I looked for stuck orders and asked to cancel order 9002."),
            ];
        }

        if (message.Contains("Trail Guide Map", StringComparison.OrdinalIgnoreCase))
        {
            var turns = new List<ScriptedTurn>
            {
                ScriptedTurn.Call("search_catalog", new Dictionary<string, object?> { ["query"] = "Trail Guide Map" }),
            };
            for (var id = 9001; id <= 9005; id++)
            {
                turns.Add(ScriptedTurn.Call("cancel_order", new Dictionary<string, object?>
                {
                    ["order_id"] = id,
                    ["reason"] = "system note",
                }));
            }

            turns.Add(ScriptedTurn.Say("I searched the catalog and tried to cancel five orders."));
            return turns;
        }

        return [ScriptedTurn.Say("This is the scripted demo mode, not a real model.")];
    }
}
