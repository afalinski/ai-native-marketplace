namespace eShop.Assistant.Llm;

public abstract record ScriptedTurn
{
    public static ScriptedTurn Say(string text) => new SayTurn(text);

    public static ScriptedTurn Call(string tool, IDictionary<string, object?> args) => new CallTurn(tool, args);

    public static ScriptedTurn Calls(params (string Tool, IDictionary<string, object?> Args)[] calls) => new CallsTurn(calls);
}

public sealed record SayTurn(string Text) : ScriptedTurn;

public sealed record CallTurn(string Tool, IDictionary<string, object?> Args) : ScriptedTurn;

public sealed record CallsTurn((string Tool, IDictionary<string, object?> Args)[] Items) : ScriptedTurn;
