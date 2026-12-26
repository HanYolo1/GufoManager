using GufoManager.Core.Gateway;
using GufoManager.Core.Servers;
using Xunit;

namespace GufoManager.Tests;

/// <summary>Redesign: the Gateway knows setups by nickname; a model's plain name means its default setup.</summary>
public class GatewaySetupTests
{
    private static GatewayServer S(string id, string nick, bool def, bool running, int port) =>
        new(id, nick, "llm", $"http://127.0.0.1:{port}/v1", running ? "qwen4-35b" : "", "qwen4-35b", running, false, nick, def);

    [Fact]
    public void A_nickname_routes_to_its_setup_and_the_model_name_to_the_default()
    {
        var main = S("a", "qwen4-35b", true, true, 8080);
        var longer = S("b", "qwen4-35b-long", false, true, 8081);
        var now = new GatewaySnapshot(new[] { longer, main }, Array.Empty<ModelGroup>(), Array.Empty<ModelGroup>());
        Assert.Same(longer, GatewayRouter.Resolve("qwen4-35b-long", now).Server);
        Assert.Same(main, GatewayRouter.Resolve("QWEN4-35B", now).Server);
        Assert.Equal("qwen4-35b", GatewayRouter.Resolve("qwen4-35b-long", now).Model);   // sent upstream as the served name
        Assert.Equal(new[] { "qwen4-35b-long", "qwen4-35b" }, GatewayRouter.Names(now).Select(n => n.Name));
    }

    [Fact]
    public void A_stopped_setup_may_be_started_only_when_allowed()
    {
        var longer = S("b", "qwen4-35b-long", false, false, 8081);
        var p = new ModelGroup { Id = "p", Name = "Long", Models = { "b" } };
        var inGroup = new GatewaySnapshot(new[] { longer }, new[] { p }, new[] { p });
        Assert.Same(longer, GatewayRouter.Resolve("qwen4-35b-long", inGroup).Startable);
        var notIn = new GatewaySnapshot(new[] { longer }, new[] { new ModelGroup { Id = "q", Name = "Other" } }, Array.Empty<ModelGroup>());
        var r = GatewayRouter.Resolve("qwen4-35b-long", notIn);
        Assert.Null(r.Startable);
        Assert.Equal(503, r.Status);
        Assert.Same(longer, GatewayRouter.Resolve("qwen4-35b-long", notIn with { StartAny = true }).Startable);
    }
}
