#nullable enable
namespace StpSDK;

/// <summary>
/// STP did not serve the method at all: it said it has no handler for it, or it refused with no reason,
/// which is how older releases answer a method they do not know. The usual cause is an STP older than the
/// method.
/// </summary>
/// <remarks>
/// It derives from <see cref="StpException"/>, so existing handlers still catch it. The object-set loads with
/// a timeout throw <see cref="StpObjectSetLoadException"/> for every refusal; there, this is the inner
/// exception. An event is never refused: an older STP just does not send it.
/// </remarks>
public class StpMethodNotServedException : StpException
{
    /// <summary>The method that was called, by its name in the contract, such as <c>GetNaming</c>.</summary>
    public string Method { get; }

    /// <summary>
    /// The first STP release that serves the method, or null when that is not documented
    /// (<see cref="StpReleases.FirstServing"/>).
    /// </summary>
    public string? FirstRelease { get; }

    /// <summary>What STP said, or null when it gave no reason.</summary>
    public string? EngineReason { get; }

    public StpMethodNotServedException(string message, string method, string? engineReason)
        : base(message, null!)
    {
        Method = method;
        FirstRelease = StpReleases.FirstServing(method);
        EngineReason = engineReason;
    }
}
