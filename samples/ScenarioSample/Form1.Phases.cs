using StpSDK;

namespace StpSDKSample;

/// <summary>
/// Phases of the plan (STP 5.12.1): named, coloured ranges of time slots that everyone in the session shares.
/// They are read with GetPhasesAsync and followed live through PhaseAdded / PhaseModified / PhaseDeleted.
/// </summary>
/// <remarks>
/// A change or a delete names the version it was made from, the phase's DbVersion; a write over a version
/// someone else changed meanwhile answers "stale", and is not applied.
/// </remarks>
public partial class Form1
{
    #region Phase state
    // The plan's phases, by id
    private readonly Dictionary<string, StpPhase> _phases = new();
    private string _lastChangedPhase;

    private ToolPanel _phasePanel;
    private ListView _listPhases;
    private TextBox _textPhaseName;
    private NumericUpDown _numberPhaseStart;
    private NumericUpDown _numberPhaseEnd;
    private ComboBox _comboPhaseColor;
    #endregion

    #region Phase events
    /// <summary>
    /// Subscribe to the phase events. Called before connecting, like every other subscription. They come for
    /// the changes of every client of the session, this one included
    /// </summary>
    private void SubscribePhaseEvents()
    {
        _stpRecognizer.OnPhaseAdded += (poid, phase, isUndo, batchId) => ShowPhase("ADDED", phase, isUndo);
        _stpRecognizer.OnPhaseModified += (poid, phase, isUndo, batchId) => ShowPhase("MODIFIED", phase, isUndo);
        _stpRecognizer.OnPhaseDeleted += (poid, isUndo, batchId) =>
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"PHASE DELETED{(isUndo ? " (undo)" : "")}:\t{poid}");
            lock (_phases) { _phases.Remove(poid); }
            RefreshPhaseList();
        };
        // A new or loaded plan has its own phases, and drops the old ones without a PhaseDeleted
        _stpRecognizer.OnNewScenario += () => _phasePanel?.OnUi(async () => await PhaseOp(LoadPhases));
    }

    private void ShowPhase(string what, StpPhase phase, bool isUndo)
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info,
            $"PHASE {what}{(isUndo ? " (undo)" : "")}:\t{phase.Poid}\t{phase.Name}\t{phase.StartTime}-{phase.EndTime}\t{phase.Color}");
        lock (_phases) { _phases[phase.Poid] = phase; }
        RefreshPhaseList();
    }
    #endregion

    #region Phase panel
    /// <summary>
    /// Build the phase panel, and a toolbar button that shows it
    /// </summary>
    private void ShowPhasePanel()
    {
        if (_phasePanel == null)
        {
            _listPhases = ToolPanel.NewList(("Name", 160), ("First slot", 70), ("Last slot", 70), ("Colour", 80), ("Id", 200));
            _phasePanel = new ToolPanel(this, "Phases", new Size(640, 300), _listPhases);
            _textPhaseName = _phasePanel.AddControl(new TextBox { Width = 140, PlaceholderText = "Phase name" });
            _phasePanel.AddLabel("Slots");
            _numberPhaseStart = _phasePanel.AddControl(new NumericUpDown { Width = 50 });
            _phasePanel.AddLabel("to");
            _numberPhaseEnd = _phasePanel.AddControl(new NumericUpDown { Width = 50, Value = 4 });
            // The names this SDK knows. A later STP may send another, which is kept when nothing else is chosen
            _comboPhaseColor = _phasePanel.AddControl(new ComboBox { Width = 170, DropDownStyle = ComboBoxStyle.DropDownList });
            _comboPhaseColor.Items.Add("(STP chooses / unchanged)");
            _comboPhaseColor.Items.AddRange(StpPhase.ColorNames.ToArray());
            _comboPhaseColor.SelectedIndex = 0;
            _phasePanel.AddButton("Reload", async (s, e) => await PhaseOp(LoadPhases));
            _phasePanel.AddButton("Add", ButtonPhaseAdd_Click);
            _phasePanel.AddButton("Update selected", ButtonPhaseUpdate_Click);
            _phasePanel.AddButton("Delete selected", ButtonPhaseDelete_Click);
            _phasePanel.AddButton("Undo last", ButtonPhaseUndo_Click);
            _listPhases.SelectedIndexChanged += (s, e) =>
            {
                if (SelectedPhase(quiet: true) is not { } phase) return;
                _textPhaseName.Text = phase.Name;
                _numberPhaseEnd.Maximum = Math.Max(_numberPhaseEnd.Maximum, phase.EndTime);
                _numberPhaseStart.Maximum = _numberPhaseEnd.Maximum;
                _numberPhaseStart.Value = phase.StartTime;
                _numberPhaseEnd.Value = phase.EndTime;
                _comboPhaseColor.SelectedIndex = 0;
            };

            toolStrip1.Items.Add(new ToolStripButton("Phases", null, (s, e) => _phasePanel.Show()));
        }
        _phasePanel.Show();
    }

    private void RefreshPhaseList()
    {
        _phasePanel?.OnUi(() =>
        {
            string selected = SelectedPhase(quiet: true)?.Poid;
            List<StpPhase> phases;
            lock (_phases) { phases = _phases.Values.OrderBy(p => p.StartTime).ToList(); }
            _listPhases.BeginUpdate();
            _listPhases.Items.Clear();
            foreach (var phase in phases)
            {
                var item = new ListViewItem(phase.Name) { Tag = phase, Selected = phase.Poid == selected };
                item.SubItems.Add(phase.StartTime.ToString());
                item.SubItems.Add(phase.EndTime.ToString());
                item.SubItems.Add(phase.Color);
                item.SubItems.Add(phase.Poid);
                _listPhases.Items.Add(item);
            }
            _listPhases.EndUpdate();
        });
    }

    private StpPhase SelectedPhase(bool quiet = false)
    {
        if (_listPhases.SelectedItems.Count > 0) return (StpPhase)_listPhases.SelectedItems[0].Tag;
        if (!quiet) StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, "Select a phase first");
        return null;
    }

    /// <summary>
    /// The phase as typed. For a change, what the panel does not show (its description) is the selected phase's;
    /// without Extensions STP keeps the stored ones
    /// </summary>
    private StpPhase TypedPhase(StpPhase from = null) => new()
    {
        Poid = from?.Poid,
        Name = _textPhaseName.Text,
        StartTime = (int)_numberPhaseStart.Value,
        EndTime = (int)_numberPhaseEnd.Value,
        Color = _comboPhaseColor.SelectedIndex > 0 ? (string)_comboPhaseColor.SelectedItem : from?.Color,
        Description = from?.Description,
    };

    /// <summary>
    /// Run a phase call, showing refusals and failures in the log
    /// </summary>
    private async Task PhaseOp(Func<Task> action)
    {
        if (_phasePanel == null) return;
        _phasePanel.Enabled = false;
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, $"Phase operation failed: {ex.Message}");
        }
        finally
        {
            _phasePanel.Enabled = true;
        }
    }

    // A refusal (stale, gone, name_taken...) is an answer, not an exception
    private async Task WritePhase(string what, Func<Task<StpPhaseOutcome>> write) => await PhaseOp(async () =>
    {
        StpPhaseOutcome r = await write();
        if (r.IsDone && r.Phase != null) _lastChangedPhase = r.Phase.Poid;
        ShowResult(what, r.Status, r.Message);
    });
    #endregion

    #region Phase buttons
    private async Task LoadPhases()
    {
        List<StpPhase> phases = await _stpRecognizer.GetPhasesAsync();
        lock (_phases)
        {
            _phases.Clear();
            foreach (var p in phases) _phases[p.Poid] = p;
        }
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"{phases.Count} phases");
        RefreshPhaseList();
    }

    /// <summary>
    /// Add a phase. STP gives it its id, and a colour when none is chosen
    /// </summary>
    private async void ButtonPhaseAdd_Click(object sender, EventArgs e) =>
        await WritePhase("Add phase", () => _stpRecognizer.AddPhaseAsync(TypedPhase()));

    /// <summary>
    /// Change the selected phase, from the version shown. Someone else's change meanwhile answers stale
    /// </summary>
    private async void ButtonPhaseUpdate_Click(object sender, EventArgs e)
    {
        if (SelectedPhase() is not { } phase) return;
        await WritePhase("Update phase", () => _stpRecognizer.UpdatePhaseAsync(TypedPhase(phase), phase.DbVersion));
    }

    /// <summary>
    /// Delete the selected phase, from the version shown
    /// </summary>
    private async void ButtonPhaseDelete_Click(object sender, EventArgs e)
    {
        if (SelectedPhase() is not { } phase) return;
        _lastChangedPhase = phase.Poid;
        await WritePhase("Delete phase", () => _stpRecognizer.DeletePhaseAsync(phase.Poid, phase.DbVersion));
    }

    /// <summary>
    /// Undo the last change made here. It comes back as a phase event with isUndo true
    /// </summary>
    private void ButtonPhaseUndo_Click(object sender, EventArgs e)
    {
        if (_lastChangedPhase != null) _stpRecognizer.UndoLastOp(_lastChangedPhase);
        else StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, "No phase was changed here yet");
    }
    #endregion
}
