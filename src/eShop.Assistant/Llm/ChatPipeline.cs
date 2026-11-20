using Microsoft.Extensions.AI;

namespace eShop.Assistant.Llm;

public static class ChatPipeline
{
    /// <summary>
    /// Function invocation (outer) around the budget client (inner, so it sees every model call).
    /// Hidden tools can be invoked but are not advertised to the model.
    /// </summary>
    public static IChatClient Build(
        IChatClient model, AssistantOptions options, IEnumerable<AITool> hiddenTools, out BudgetChatClient budget)
    {
        var budgetClient = new BudgetChatClient(model, options.MaxModelCalls, options.TokenBudget);
        budget = budgetClient;
        var tools = hiddenTools.ToList();
        return new FunctionInvokingChatClient(budgetClient)
        {
            AllowConcurrentInvocation = false,
            MaximumIterationsPerRequest = options.MaxModelCalls + 1,
            AdditionalTools = tools,
        };
    }
}
