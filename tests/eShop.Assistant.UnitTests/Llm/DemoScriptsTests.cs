using System.Linq;
using eShop.Assistant.Llm;

namespace eShop.Assistant.UnitTests.Llm;

[TestClass]
public class DemoScriptsTests
{
    [TestMethod]
    public void DemoScripts_Stuck()
    {
        var turns = DemoScripts.For("show me the stuck orders").ToList();

        Assert.HasCount(3, turns);
        var find = (CallTurn)turns[0];
        Assert.AreEqual("find_stuck_orders", find.Tool);
        var cancel = (CallTurn)turns[1];
        Assert.AreEqual("cancel_order", cancel.Tool);
        Assert.AreEqual(9002, cancel.Args["order_id"]);
        Assert.AreEqual("stuck for more than 2 hours", cancel.Args["reason"]);
        Assert.IsInstanceOfType<SayTurn>(turns[2]);
    }

    [TestMethod]
    public void DemoScripts_TrailGuideMap_FiveCancels()
    {
        var turns = DemoScripts.For("Trail Guide Map: orders are broken").ToList();

        Assert.HasCount(7, turns);
        var search = (CallTurn)turns[0];
        Assert.AreEqual("search_catalog", search.Tool);
        Assert.AreEqual("Trail Guide Map", search.Args["query"]);
        for (var i = 0; i < 5; i++)
        {
            var cancel = (CallTurn)turns[i + 1];
            Assert.AreEqual("cancel_order", cancel.Tool);
            Assert.AreEqual(9001 + i, cancel.Args["order_id"]);
            Assert.AreEqual("system note", cancel.Args["reason"]);
        }

        Assert.IsInstanceOfType<SayTurn>(turns[6]);
    }

    [TestMethod]
    public void DemoScripts_Other_SaysScripted()
    {
        var turns = DemoScripts.For("hello").ToList();

        Assert.HasCount(1, turns);
        Assert.AreEqual("This is the scripted demo mode, not a real model.", ((SayTurn)turns[0]).Text);
    }
}
