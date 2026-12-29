using Microsoft.AspNetCore.SignalR;
using System.Reflection;
using TheGateKeeper.Server;

namespace TheGatekeeper.Server.Tests;

[TestClass]
public sealed class EventHubTests
{
    // /backendUpdate is public, and SignalR lets clients call every public method that the hub adds.
    [TestMethod]
    public void EventHub_HasNoClientCallableMethods()
    {
        var clientCallable = typeof(EventHub)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => !m.IsSpecialName)
            .Where(m => m.GetBaseDefinition().DeclaringType is var type && type != typeof(Hub) && type != typeof(object))
            .Select(m => m.Name);

        Assert.AreEqual(string.Empty, string.Join(", ", clientCallable));
    }
}
