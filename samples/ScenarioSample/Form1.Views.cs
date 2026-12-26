using Newtonsoft.Json.Linq;
using StpSDK;

namespace StpSDKSample;

/// <summary>
/// Saved views (STP 5.12.1): named filters kept with the plan, and a Shared library of views every plan on
/// the server can read. The plan's views are read with GetPlanViewsAsync and followed live through
/// PlanViewAdded / PlanViewModified / PlanViewDeleted; the Shared library is read with ListSharedViewsAsync
/// and followed through SharedViewChanged.
/// </summary>
/// <remarks>
/// The SDK keeps a view's filter as raw JSON: it sends what it is given and hands back what the engine
/// stored. This sample takes the filter as JSON text, and round-trips the filters of existing views.
/// Every write but a first publish names the stamp of the version it was made from; a write over a
/// version someone else changed meanwhile answers "stale", and is not applied.
/// </remarks>
public partial class Form1
{
    #region Saved view state
    // The plan's views and the Shared library's, by id
    private readonly Dictionary<string, SavedView> _planViews = new();
    private readonly Dictionary<string, SavedView> _sharedViews = new();

    private ToolPanel _viewPanel;
    private ListView _listViews;
    private TextBox _textViewName;
    private TextBox _textViewFilter;
    #endregion

    #region Saved view events
    /// <summary>
    /// Subscribe to the saved view events. Called before connecting, like every other subscription
    /// </summary>
    private void SubscribeViewEvents()
    {
        _stpRecognizer.OnPlanViewAdded += (poid, view, isUndo, batchId) => ShowPlanView("ADDED", view);
        _stpRecognizer.OnPlanViewModified += (poid, view, isUndo, batchId) => ShowPlanView("MODIFIED", view);
        _stpRecognizer.OnPlanViewDeleted += (poid, isUndo, batchId) =>
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"PLAN VIEW DELETED:\t{poid}");
            lock (_planViews) { _planViews.Remove(poid); }
            RefreshViewList();
        };
        _stpRecognizer.OnSharedViewChanged += (action, id, view) =>
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"SHARED VIEW {action.ToUpperInvariant()}:\t{id}\t{view?.Name}");
            lock (_sharedViews)
            {
                if (view == null) _sharedViews.Remove(id);
                else _sharedViews[id] = view;
            }
            RefreshViewList();
        };
        // A new or loaded plan has its own views, and drops the old ones without a PlanViewDeleted
        _stpRecognizer.OnNewScenario += async () => await ViewOp(LoadViews);
    }

    private void ShowPlanView(string what, SavedView view)
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"PLAN VIEW {what}:\t{view.Id}\t{view.Name}\t{view.Author}");
        lock (_planViews) { _planViews[view.Id] = view; }
        RefreshViewList();
    }
    #endregion

    #region Saved view panel
    /// <summary>
    /// Build the saved view panel, and a toolbar button that shows it
    /// </summary>
    private void ShowViewPanel()
    {
        if (_viewPanel == null)
        {
            _listViews = ToolPanel.NewList(("Where", 60), ("Name", 140), ("Author", 90), ("Written (UTC)", 170), ("Id", 120));
            _viewPanel = new ToolPanel(this, "Saved views", new Size(720, 340), _listViews);
            _textViewName = _viewPanel.AddControl(new TextBox { Width = 140, PlaceholderText = "View name" });
            _textViewFilter = _viewPanel.AddControl(new TextBox { Width = 220, PlaceholderText = "Filter (JSON)" });
            _viewPanel.AddButton("Reload", async (s, e) => await ViewOp(LoadViews));
            _viewPanel.AddButton("Add to plan", ButtonViewAdd_Click);
            _viewPanel.AddButton("Update selected", ButtonViewUpdate_Click);
            _viewPanel.AddButton("Delete selected", ButtonViewDelete_Click);
            _viewPanel.AddButton("Publish selected", ButtonViewPublish_Click);
            _listViews.SelectedIndexChanged += (s, e) =>
            {
                var (_, view) = SelectedView(quiet: true);
                if (view == null) return;
                _textViewName.Text = view.Name;
                _textViewFilter.Text = view.Filter?.ToString(Newtonsoft.Json.Formatting.None);
            };

            toolStrip1.Items.Add(new ToolStripButton("Saved views", null, (s, e) => _viewPanel.Show()));
        }
        _viewPanel.Show();
    }

    private void RefreshViewList()
    {
        _viewPanel?.OnUi(() =>
        {
            _listViews.BeginUpdate();
            _listViews.Items.Clear();
            List<SavedView> plan, shared;
            lock (_planViews) { plan = _planViews.Values.ToList(); }
            lock (_sharedViews) { shared = _sharedViews.Values.ToList(); }
            foreach (var (where, view) in plan.Select(v => ("plan", v)).Concat(shared.Select(v => ("shared", v))))
            {
                var item = new ListViewItem(where) { Tag = (where, view) };
                item.SubItems.Add(view.Name);
                item.SubItems.Add(view.Author);
                item.SubItems.Add(view.Written);
                item.SubItems.Add(view.Id);
                _listViews.Items.Add(item);
            }
            _listViews.EndUpdate();
        });
    }

    private (string Where, SavedView View) SelectedView(bool quiet = false)
    {
        if (_listViews.SelectedItems.Count > 0) return ((string, SavedView))_listViews.SelectedItems[0].Tag;
        if (!quiet) StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, "Select a view first");
        return (null, null);
    }

    /// <summary>
    /// The view as typed: the selected view's id (or a new one), the name and the filter JSON
    /// </summary>
    private SavedViewInput TypedView(string id)
    {
        return new SavedViewInput
        {
            Id = id ?? Guid.NewGuid().ToString(),
            Name = _textViewName.Text.Trim(),
            Filter = string.IsNullOrWhiteSpace(_textViewFilter.Text) ? new JObject() : JObject.Parse(_textViewFilter.Text),
        };
    }

    /// <summary>
    /// Run a view call, showing refusals and failures in the log
    /// </summary>
    private async Task ViewOp(Func<Task> action)
    {
        if (_viewPanel == null) return;
        _viewPanel.Enabled = false;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, $"Saved view operation failed: {ex.Message}");
        }
        finally
        {
            _viewPanel.Enabled = true;
        }
    }

    private void ShowResult(string what, string status, string message)
    {
        // "done" is the only status that changed anything; the others say why not (stale, gone, name_taken...)
        var level = status == PlanViewStatus.Done ? StpRecognizer.StpMessageLevel.Info : StpRecognizer.StpMessageLevel.Warning;
        StpRecognizer_OnStpMessage(level, $"{what}: {status}{(message != null ? " - " + message : "")}");
    }
    #endregion

    #region Saved view buttons
    /// <summary>
    /// Read the plan's views and the Shared library. The library may be unavailable (for example on a
    /// server without one): the answer says so, with the reason
    /// </summary>
    private async Task LoadViews()
    {
        List<SavedView> plan = await _stpRecognizer.GetPlanViewsAsync();
        SharedViewList shared = await _stpRecognizer.ListSharedViewsAsync();
        lock (_planViews)
        {
            _planViews.Clear();
            foreach (var v in plan) _planViews[v.Id] = v;
        }
        lock (_sharedViews)
        {
            _sharedViews.Clear();
            foreach (var v in shared?.Views ?? new List<SavedView>()) _sharedViews[v.Id] = v;
        }
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, shared?.Available == true
            ? $"{plan.Count} plan views, {shared.Views?.Count ?? 0} shared views"
            : $"{plan.Count} plan views; Shared library unavailable: {shared?.Reason}");
        RefreshViewList();
    }

    /// <summary>
    /// Add a new view to the plan. PlanViewAdded goes to every client of the session
    /// </summary>
    private async void ButtonViewAdd_Click(object sender, EventArgs e)
    {
        await ViewOp(async () =>
        {
            PlanViewResult r = await _stpRecognizer.AddPlanViewAsync(TypedView(null));
            ShowResult("Add view", r.Status, r.Message);
        });
    }

    /// <summary>
    /// Change the selected plan view, from the version shown. Someone else's change meanwhile answers stale
    /// </summary>
    private async void ButtonViewUpdate_Click(object sender, EventArgs e)
    {
        var (where, view) = SelectedView();
        if (view == null) return;
        await ViewOp(async () =>
        {
            if (where == "plan")
            {
                PlanViewResult r = await _stpRecognizer.UpdatePlanViewAsync(TypedView(view.Id), view.Stamp);
                ShowResult("Update view", r.Status, r.Message);
            }
            else
            {
                // A Shared view is changed by publishing it again, from the version shown
                SharedViewResult r = await _stpRecognizer.PublishSharedViewAsync(TypedView(view.Id), view.Stamp);
                ShowResult("Update shared view", r.Status, r.Message);
            }
        });
    }

    /// <summary>
    /// Delete the selected view, from the version shown
    /// </summary>
    private async void ButtonViewDelete_Click(object sender, EventArgs e)
    {
        var (where, view) = SelectedView();
        if (view == null) return;
        await ViewOp(async () =>
        {
            if (where == "plan")
            {
                PlanViewResult r = await _stpRecognizer.DeletePlanViewAsync(view.Id, view.Stamp);
                ShowResult("Delete view", r.Status, r.Message);
            }
            else
            {
                SharedViewResult r = await _stpRecognizer.DeleteSharedViewAsync(view.Id, view.Stamp);
                ShowResult("Delete shared view", r.Status, r.Message);
            }
        });
    }

    /// <summary>
    /// Publish the selected plan view to the Shared library, as a new Shared view (a blank stamp).
    /// A name another Shared view has answers name_taken
    /// </summary>
    private async void ButtonViewPublish_Click(object sender, EventArgs e)
    {
        var (where, view) = SelectedView();
        if (view == null) return;
        if (where != "plan")
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, "Select a plan view to publish");
            return;
        }
        await ViewOp(async () =>
        {
            SharedViewResult r = await _stpRecognizer.PublishSharedViewAsync(SavedViewInput.From(view));
            ShowResult("Publish view", r.Status, r.Message);
        });
    }
    #endregion
}
