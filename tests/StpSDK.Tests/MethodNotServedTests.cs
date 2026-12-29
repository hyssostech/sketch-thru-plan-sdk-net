#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StpSDK.Tests;

/// <summary>
/// STP-2103. What a client gets when it calls a method that an older STP does not serve. The real
/// connector and recognizer run against a fake STP; the messages are the ones sdk-js gives.
/// </summary>
[TestFixture]
public class MethodNotServedTests
{
    /// <summary>The text the contract gives for a method an engine does not dispatch.</summary>
    private static string NoHandler(string method) => $"No handler for method '{method}' - the WebSocketsBridge does not dispatch it";

    /// <summary>The real connector's send, wait and answer handling, over a fake STP instead of a socket.</summary>
    private sealed class FakeStp : MetadataStubConnectorBase
    {
        private readonly StpJsonRpcConnector _connector = new(null, "ws://127.0.0.1:1/");
        private readonly JToken? _refusal;
        private readonly bool _answers;

        private FakeStp(bool answers, JToken? refusal) { _answers = answers; _refusal = refusal; }

        public static FakeStp Refusing(string? reason) => new(true, reason == null ? JValue.CreateNull() : new JValue(reason));
        public static FakeStp Silent() => new(false, null);

        public override Task<string> SendRequestAsync(string jsonMessage, int cookie, int timeoutMs = 30000, CancellationToken ct = default) =>
            _connector.SendAndAwaitAsync(StpJsonRpcConnector.BuildRequestMessage(jsonMessage, cookie, timeoutMs / 1000), cookie,
                _answers ? timeoutMs : 20, _ =>
                {
                    if (!_answers) return;
                    var answer = new JObject
                    {
                        ["method"] = "RequestResponse",
                        ["params"] = new JObject { ["cookie"] = cookie, ["success"] = false, ["result"] = _refusal },
                    };
                    _connector.ProcessMessageAsync(answer.ToString());
                }, ct);
    }

    private static Task Call(FakeStp stp, string method) =>
        stp.SendRequestAsync(new JObject { ["method"] = method, ["params"] = new JObject(), ["id"] = 7 }.ToString(), 7);

    [Test]
    public void NoHandler_NamesTheMethodAndTheRelease()
    {
        var stp = new StpRecognizer(FakeStp.Refusing(NoHandler("GetNaming")));
        var ex = Assert.CatchAsync<StpException>(async () => await stp.GetNamingAsync())!;
        Assert.That(ex.Message, Is.EqualTo(
            "This STP does not serve GetNaming. STP 5.12.1 is the first release that does. STP said: " + NoHandler("GetNaming")));
        Assert.That(ex, Is.TypeOf<StpMethodNotServedException>());
        var notServed = (StpMethodNotServedException)ex;
        Assert.That((notServed.Method, notServed.FirstRelease, notServed.EngineReason),
            Is.EqualTo(("GetNaming", "5.12.1", NoHandler("GetNaming"))));
    }

    [Test]
    public void NoHandler_SaysSo_WhenNoPublicTextGivesTheRelease()
    {
        var ex = Assert.CatchAsync<StpException>(() => Call(FakeStp.Refusing(NoHandler("AddCoa")), "AddCoa"))!;
        Assert.That(ex.Message, Does.StartWith("This STP does not serve AddCoa. The first STP release that does is not documented. STP said: "));
        Assert.That(((StpMethodNotServedException)ex).FirstRelease, Is.Null);
    }

    [Test]
    public void NoReason_IsWordedAsTheLikelyCause()
    {
        var stp = new StpRecognizer(FakeStp.Refusing(null));
        var ex = Assert.CatchAsync<StpException>(async () => await stp.GetTaskHistoryAsync("poid-1"))!;
        Assert.That(ex.Message, Does.StartWith("STP refused the request and gave no reason. The usual cause is"));
        Assert.That(ex.Message, Does.EndWith("The method is GetTaskHistory; STP 5.12 is the first release that serves it."));
        Assert.That(ex, Is.TypeOf<StpMethodNotServedException>());
        Assert.That(((StpMethodNotServedException)ex).EngineReason, Is.Null);
    }

    [Test]
    public void NoReason_ForRegister_IsAPlainRefusal()
    {
        // Every STP serves Register, so a bare refusal of it means something else.
        var ex = Assert.CatchAsync<StpException>(() => Call(FakeStp.Refusing(null), "Register"))!;
        Assert.That(ex, Is.TypeOf<StpException>());
        Assert.That(ex.Message, Does.Not.Contain("Register"));
    }

    [Test]
    public void AnyOtherReason_IsLeftAsStpWordedIt()
    {
        var stp = new StpRecognizer(FakeStp.Refusing("no plan is loaded"));
        var ex = Assert.CatchAsync<StpException>(async () => await stp.GetNamingAsync())!;
        Assert.That(ex, Is.TypeOf<StpException>());
        Assert.That(ex.Message, Is.EqualTo("no plan is loaded"));
    }

    [Test]
    public void NoHandler_ForAnotherMethod_DoesNotBlameTheCalledOne()
    {
        var stp = new StpRecognizer(FakeStp.Refusing(NoHandler("SomethingElse")));
        var ex = Assert.CatchAsync<StpException>(async () => await stp.GetNamingAsync())!;
        Assert.That(ex, Is.TypeOf<StpException>());
        Assert.That(ex.Message, Is.EqualTo(NoHandler("SomethingElse")));
    }

    [Test]
    public void NoAnswer_NamesTheMethodAndTheRelease()
    {
        var stp = new StpRecognizer(FakeStp.Silent());
        var ex = Assert.ThrowsAsync<TimeoutException>(async () => await stp.GetNamingAsync())!;
        Assert.That(ex.Message, Is.EqualTo(
            "Request timed out after 20ms: STP did not answer GetNaming. STP 5.12.1 is the first release that serves it."));
    }

    [Test]
    public void NoAnswer_NamesOnlyTheMethod_WhenTheReleaseIsNotDocumented()
    {
        var ex = Assert.ThrowsAsync<TimeoutException>(() => Call(FakeStp.Silent(), "AddCoa"))!;
        Assert.That(ex.Message, Is.EqualTo("Request timed out after 20ms: STP did not answer AddCoa."));
    }

    [TestCase(null)]
    [TestCase("No handler for method 'PublishNaming' - the WebSocketsBridge does not dispatch it")]
    public void PublishNaming_OnAnOlderStp_IsNotServed_NotAPublishResult(string? reason)
    {
        var stp = new StpRecognizer(FakeStp.Refusing(reason));
        Assert.ThrowsAsync<StpMethodNotServedException>(async () => await stp.PublishNamingAsync(NamingTarget.Global, null));
    }

    [Test]
    public void AnObjectSetLoadThatIsNotServed_KeepsItsOwnType_AndCarriesTheRefusal()
    {
        var stp = new StpRecognizer(FakeStp.Refusing(NoHandler("ImportPlanDataFromObjectSet")));
        var ex = Assert.CatchAsync<StpException>(async () => await stp.ImportSTPDataAsync(new ObjectSet(), TimeSpan.FromSeconds(1)))!;
        Assert.That(ex, Is.TypeOf<StpObjectSetLoadException>());
        Assert.That(ex.Message, Does.StartWith("This STP does not serve ImportPlanDataFromObjectSet."));
        Assert.That(ex.InnerException, Is.TypeOf<StpMethodNotServedException>());
    }
}
