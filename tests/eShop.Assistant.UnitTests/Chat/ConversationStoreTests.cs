#nullable enable
using System.Linq;
using eShop.Assistant;
using eShop.Assistant.Chat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace eShop.Assistant.UnitTests.Chat;

[TestClass]
public class ConversationStoreTests
{
    private readonly FakeTimeProvider _time = new();

    private ConversationStore Store(int cap = 2, int idleMinutes = 120) => new(
        Options.Create(new AssistantOptions
        {
            HistoryMessages = 20,
            MaxConversationsPerUser = cap,
            ConversationIdleMinutes = idleMinutes,
        }),
        _time);

    private static void Say(ConversationStore store, string sub, string id, string text = "hi") =>
        store.Append(sub, id, [new ChatMessage(ChatRole.User, text)]);

    [TestMethod]
    public void OverTheCap_TheLeastRecentlyUsedConversationIsEvicted()
    {
        var store = Store(cap: 2);
        Say(store, "u1", "a");
        _time.Advance(TimeSpan.FromSeconds(1));
        Say(store, "u1", "b");
        _time.Advance(TimeSpan.FromSeconds(1));
        // Reading is a use: "b" is now the oldest.
        Assert.HasCount(1, store.History("u1", "a"));
        _time.Advance(TimeSpan.FromSeconds(1));

        Say(store, "u1", "c");

        Assert.HasCount(1, store.History("u1", "a"));
        Assert.IsEmpty(store.History("u1", "b"));
        Assert.HasCount(1, store.History("u1", "c"));
    }

    [TestMethod]
    public void GetOrCreate_CountsAgainstTheCapOfThatUser()
    {
        var store = Store(cap: 2);
        Say(store, "u1", "a");
        Say(store, "u1", "b");

        store.GetOrCreate("u1", null);

        Assert.IsEmpty(store.History("u1", "a"));
        Assert.HasCount(1, store.History("u1", "b"));
    }

    [TestMethod]
    public void TheCapIsPerUser()
    {
        var store = Store(cap: 1);
        Say(store, "u1", "a", "mine");
        Say(store, "u2", "a", "theirs");
        Say(store, "u2", "b");

        Assert.AreEqual("mine", store.History("u1", "a").Single().Text);
        Assert.IsEmpty(store.History("u2", "a"));
    }

    [TestMethod]
    public void IdleConversation_Expires()
    {
        var store = Store(idleMinutes: 120);
        Say(store, "u1", "a");

        _time.Advance(TimeSpan.FromMinutes(119));
        Assert.HasCount(1, store.History("u1", "a"));
        _time.Advance(TimeSpan.FromMinutes(119));
        Assert.HasCount(1, store.History("u1", "a"));

        _time.Advance(TimeSpan.FromMinutes(120));
        Assert.IsEmpty(store.History("u1", "a"));
    }

    [TestMethod]
    public void AWrite_RemovesIdleConversationsOfEveryUser()
    {
        var store = Store(idleMinutes: 1);
        Say(store, "u1", "a");
        _time.Advance(TimeSpan.FromMinutes(1));

        Say(store, "u2", "b");

        Assert.AreEqual(1, store.Count);
    }

    [TestMethod]
    public void ResolveId_GeneratesAndValidates()
    {
        Assert.AreEqual(32, ConversationStore.ResolveId(null).Length);
        Assert.AreEqual("abc-1", ConversationStore.ResolveId("abc-1"));
        Assert.ThrowsExactly<ArgumentException>(() => ConversationStore.ResolveId("bad id!"));
        Assert.ThrowsExactly<ArgumentException>(() => ConversationStore.ResolveId(new string('a', 65)));
    }
}
