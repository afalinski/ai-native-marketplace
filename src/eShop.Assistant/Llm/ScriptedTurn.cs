namespace eShop.Assistant.Llm;

public abstract record ScriptedTurn
{
    public static ScriptedTurn Say(string text) => new SayTurn(text);

    public static ScriptedTurn Call(string tool, IDictionary<string, object?> args) => new CallTurn(tool, args);
}

public sealed record SayTurn(string Text) : ScriptedTurn;

public sealed record CallTurn(string Tool, IDictionary<string, object?> Args) : ScriptedTurn;
