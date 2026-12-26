using StpSDK;

namespace StpSDKSample;

/// <summary>
/// Unit naming (STP 5.12.1): the naming customization in effect, read with GetNamingAsync and followed live
/// through NamingChanged. This sample only reads; PublishNamingAsync writes a layer, naming the stamp of the
/// version it was made from, and answers stale_base or refused (not an exception) when it is not applied.
/// </summary>
public partial class Form1
{
    private bool _namingButtonAdded;

    /// <summary>
    /// Subscribe to the naming event. NamingChanged is subscribed with the engine only while a handler is attached
    /// </summary>
    private void SubscribeNamingEvents()
    {
        _stpRecognizer.OnNamingChanged += notice => ShowNaming("NAMING CHANGED", notice);
    }

    /// <summary>
    /// A toolbar button that reads the naming in effect and shows it in the log
    /// </summary>
    private void AddNamingButton()
    {
        if (_namingButtonAdded) return;
        _namingButtonAdded = true;
        toolStrip1.Items.Add(new ToolStripButton("Naming", null, async (s, e) =>
        {
            try
            {
                ShowNaming("NAMING", await _stpRecognizer.GetNamingAsync());
            }
            catch (Exception ex)
            {
                StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, $"GetNaming failed: {ex.Message}");
            }
        }));
    }

    private void ShowNaming(string what, NamingNotice notice)
    {
        if (notice == null) return;
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info,
            $"{what}:\tstamp {notice.Stamp}\t{notice.Layers.Count} layers\t{notice.WordLists.Count} word lists\t{notice.NamingRows.Count} rows");
        foreach (var layer in notice.Layers)
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"\tlayer {layer.Layer}\t{layer.Stamp}");
        foreach (var issue in notice.Issues)
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, $"\t{issue.Severity} {issue.Code}: {issue.Message}");
    }
}
