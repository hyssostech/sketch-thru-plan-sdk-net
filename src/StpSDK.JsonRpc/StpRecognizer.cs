using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace StpSDK;

public enum CoaAffiliation { FRIENDLY, ENEMY }
public enum C2CIMDataType { All, Initialization, Order }

public partial class StpRecognizer : IDisposable
{
    private readonly IStpConnector _connector;
    private int _cookie;
    private const int DefaultTimeoutMs = 30000;

    // Captured from the most recent RegisterAsync call (including the one made by
    // ConnectAndRegisterAsync) so RefreshSubscriptionsAsync can re-register with the same
    // identity after a caller attaches a new handler post-connect.
    private string _registeredAgentName;
    private string _registeredMachineId;
    private string _registeredSession;

    /// <summary>
    /// The person using this client, sent as <c>Register</c>'s <c>user</c> param (contract 0.9.11,
    /// STP-1260) by every registration this recognizer makes (<see cref="ConnectAndRegisterAsync"/>,
    /// <see cref="RegisterAsync"/>, <see cref="RegisterEventsAsync"/>, <see cref="RefreshSubscriptionsAsync"/>).
    /// The task history names them as the author of this client's changes and comments; a client that
    /// registers without one cannot add comments (<see cref="AddTaskCommentAsync"/>). Leave it null for
    /// a service: the param is then omitted. Set it before registering. Needs a connector that
    /// implements <see cref="IStpExtendedConnector"/> (<see cref="StpJsonRpcConnector"/> does); with any
    /// other, registering while it is set throws <see cref="NotSupportedException"/>.
    /// </summary>
    public string User { get; set; }

    public bool IsConnected => _connector?.Connected ?? false;
    public bool IsStandAloneEngine { get; private set; }

    public static string JMSSVGPath { get; set; }

    public StpRecognizer(IStpConnector stpConnector)
    {
        _connector = stpConnector ?? throw new ArgumentNullException(nameof(stpConnector));
        _connector.OnMessage += HandleMessage;
        _connector.OnConnectionError += (msg, disabled, ex) => OnConnectionError?.Invoke(msg, disabled, ex);
    }

    #region Connection

    public async Task<string> ConnectAndRegisterAsync(
        string agentName,
        string machineId = null,
        string session = null,
        bool exitAppIfNoConnection = true,
        int secondsToRetry = 0,
        string url = null,
        CancellationToken cancellationToken = default)
    {
        bool connected = await ConnectAsync(secondsToRetry, url, cancellationToken).ConfigureAwait(false);
        if (!connected)
        {
            if (exitAppIfNoConnection)
                throw new StpCommunicationException("Failed to connect to STP engine");
            return null;
        }
        return await RegisterAsync(agentName, machineId, session, cancellationToken).ConfigureAwait(false);
    }

    public Task<bool> ConnectAsync(int secondsToRetry = 0, string url = null, CancellationToken cancellationToken = default)
    {
        string connectUrl = url
            ?? (_connector as StpJsonRpcConnector)?.Url
            ?? "ws://localhost:9599";
        return _connector.ConnectAsync(connectUrl, secondsToRetry, cancellationToken);
    }

    public async Task<string> RegisterAsync(
        string appName,
        string machineId = null,
        string session = null,
        CancellationToken cancellationToken = default)
    {
        _registeredAgentName = appName;
        _registeredMachineId = machineId;
        _registeredSession = session;

        var solvables = BuildSolvables();
        return await RegisterWithConnectorAsync(appName, solvables, machineId, session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Subscriptions are fixed at connect time: <see cref="RegisterAsync"/> (and therefore
    /// <see cref="ConnectAndRegisterAsync"/>) computes the solvables list once, from whichever
    /// On&lt;Event&gt; handlers are attached at that moment, and the engine will only ever route
    /// those events to this connection. If you attach a handler (for example
    /// <c>recognizer.OnSymbolAdded += handler;</c>) AFTER connecting, the engine keeps routing
    /// exactly the events it saw at register time - the new handler is silently never invoked,
    /// even though <see cref="IsConnected"/> still reports true. Call
    /// <see cref="RefreshSubscriptionsAsync"/> immediately after attaching any handler post-connect
    /// to rebuild the solvables list from the current handler set and re-register it with the engine.
    /// </summary>
    /// <param name="cancellationToken">Token to cancel the re-registration request.</param>
    /// <returns>The session identifier returned by the engine for the refreshed registration.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the connection is not open, or if this connection was registered through
    /// <see cref="RegisterEventsAsync"/>, which supplies an explicit event list that this method
    /// would discard. The two cases carry different messages.
    /// </exception>
    public async Task<string> RefreshSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        if (!IsConnected)
            throw new InvalidOperationException(
                "RefreshSubscriptionsAsync requires an open connection: call ConnectAndRegisterAsync " +
                "(or ConnectAsync followed by RegisterAsync) first.");
        if (_registeredAgentName == null)
            throw new InvalidOperationException(
                "RefreshSubscriptionsAsync cannot refresh this registration. It rebuilds the subscription list " +
                "from the attached On<Event> handlers, so it applies only to a registration made through " +
                "RegisterAsync or ConnectAndRegisterAsync. This connection was registered through " +
                "RegisterEventsAsync, which takes an explicit event list, and refreshing would silently " +
                "discard it. Call RegisterEventsAsync again with the events you want instead.");

        var solvables = BuildSolvables();
        return await RegisterWithConnectorAsync(_registeredAgentName, solvables, _registeredMachineId, _registeredSession, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> RegisterEventsAsync(
        string appName,
        List<string> events,
        string machineId = null,
        string session = null,
        CancellationToken cancellationToken = default)
    {
        return await RegisterWithConnectorAsync(appName, events, machineId, session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Register through the connector, adding <see cref="User"/> when it is set.</summary>
    private Task<string> RegisterWithConnectorAsync(string appName, List<string> solvables, string machineId, string session, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(User))
            return _connector.RegisterAsync(appName, solvables, machineId, session, cancellationToken);
        if (_connector is IStpExtendedConnector ext)
            return ext.RegisterAsync(appName, solvables, machineId, session, User, cancellationToken);
        throw new NotSupportedException(
            $"StpRecognizer.User is set, but the connector ({_connector.GetType().Name}) does not implement " +
            $"{nameof(IStpExtendedConnector)}, so it cannot send Register's 'user' param. Use StpJsonRpcConnector, " +
            "implement IStpExtendedConnector, or leave User null.");
    }

    public void Disconnect()
    {
        _connector.Disconnect();
    }

    public void Stop()
    {
        Disconnect();
    }

    private List<string> BuildSolvables()
    {
        var solvables = new List<string>();

        if (OnSymbolAdded != null || OnSymbolAddedExt != null) solvables.Add("SymbolAdded");
        if (OnSymbolModified != null || OnSymbolModifiedExt != null) solvables.Add("SymbolModified");
        if (OnSymbolDeleted != null || OnSymbolDeletedExt != null) solvables.Add("SymbolDeleted");
        if (OnSymbolReport != null) solvables.Add("SymbolReport");
        if (OnSymbolEdited != null || OnSymbolEditedExt != null) solvables.Add("SymbolEdited");
        if (OnTaskAdded != null || OnTaskAddedExt != null) solvables.Add("TaskAdded");
        if (OnTaskModified != null || OnTaskModifiedExt != null) solvables.Add("TaskModified");
        if (OnTaskDeleted != null || OnTaskDeletedExt != null) solvables.Add("TaskDeleted");
        if (OnTaskOrgAdded != null || OnTaskOrgAddedExt != null) solvables.Add("TaskOrgAdded");
        if (OnTaskOrgModified != null || OnTaskOrgModifiedExt != null) solvables.Add("TaskOrgModified");
        if (OnTaskOrgDeleted != null || OnTaskOrgDeletedExt != null) solvables.Add("TaskOrgDeleted");
        if (OnTaskOrgUnitAdded != null || OnTaskOrgUnitAddedExt != null) solvables.Add("TaskOrgUnitAdded");
        if (OnTaskOrgUnitModified != null || OnTaskOrgUnitModifiedExt != null) solvables.Add("TaskOrgUnitModified");
        if (OnTaskOrgUnitDeleted != null || OnTaskOrgUnitDeletedExt != null) solvables.Add("TaskOrgUnitDeleted");
        if (OnTaskOrgRelationshipAdded != null || OnTaskOrgRelationshipAddedExt != null) solvables.Add("TaskOrgRelationshipAdded");
        if (OnTaskOrgRelationshipModified != null || OnTaskOrgRelationshipModifiedExt != null) solvables.Add("TaskOrgRelationshipModified");
        if (OnTaskOrgRelationshipDeleted != null || OnTaskOrgRelationshipDeletedExt != null) solvables.Add("TaskOrgRelationshipDeleted");
        if (OnTaskOrgSwitched != null) solvables.Add("TaskOrgSwitched");
        if (OnCoaAdded != null || OnCoaAddedExt != null) solvables.Add("CoaAdded");
        if (OnCoaModified != null || OnCoaModifiedExt != null) solvables.Add("CoaModified");
        if (OnCoaDeleted != null || OnCoaDeletedExt != null) solvables.Add("CoaDeleted");
        if (OnCoaSwitched != null) solvables.Add("CoaSwitched");
        if (OnRoleSwitched != null) solvables.Add("RoleSwitched");
        if (OnAutoTaskingSwitched != null) solvables.Add("AutoTaskingSwitched");
        if (OnStpMessage != null) solvables.Add("StpMessage");
        if (OnCommand != null || OnCommandExt != null) solvables.Add("Command");
        if (OnMapOperation != null || OnMapOperationExt != null) solvables.Add("MapOperation");
        if (OnSpeechRecognized != null) solvables.Add("SpeechRecognized");
        if (OnSpeechParsed != null) solvables.Add("SpeechParsed");
        if (OnListeningStateChanged != null) solvables.Add("AudioCapture");
        if (OnListen != null) solvables.Add("Listen");
        if (OnSketchRecognized != null) solvables.Add("SketchRecognized");
        if (OnSketchIntegrated != null) solvables.Add("SketchIntegrated");
        if (OnSketchDiscarded != null) solvables.Add("SketchDiscarded");
        if (OnSpeechIntegrated != null) solvables.Add("SpeechIntegrated");
        if (OnSpeechDiscarded != null) solvables.Add("SpeechDiscarded");
        if (OnPenDown != null) solvables.Add("PenDown");
        if (OnPenUp != null) solvables.Add("PenUp");
        if (OnInkProcessed != null) solvables.Add("InkProcessed");
        if (OnNewScenario != null) solvables.Add("NewScenario");
        if (OnShutdown != null) solvables.Add("Shutdown");
        if (OnTaskEventAdded != null) solvables.Add("TaskEventAdded");
        if (OnTaskEventModified != null) solvables.Add("TaskEventModified");
        if (OnBatchStarted != null) solvables.Add("BatchStarted");
        if (OnBatchEnded != null) solvables.Add("BatchEnded");
        if (OnPlanViewAdded != null) solvables.Add("PlanViewAdded");
        if (OnPlanViewModified != null) solvables.Add("PlanViewModified");
        if (OnPlanViewDeleted != null) solvables.Add("PlanViewDeleted");
        if (OnSharedViewChanged != null) solvables.Add("SharedViewChanged");
        if (OnPhaseAdded != null) solvables.Add("PhaseAdded");
        if (OnPhaseModified != null) solvables.Add("PhaseModified");
        if (OnPhaseDeleted != null) solvables.Add("PhaseDeleted");
        if (OnNamingChanged != null) solvables.Add("NamingChanged");

        return solvables;
    }

    #endregion

    #region Message Dispatch

    private void HandleMessage(string json)
    {
        try
        {
            var msg = JObject.Parse(json);

            if (msg["result"] != null || msg["error"] != null)
                return;

            string method = msg["method"]?.ToString();
            if (string.IsNullOrEmpty(method))
                return;

            // Payload-less events. The engine bridge relays these with SendEvent(name, null), and
            // its JsonMessage.WriteJson writes "params" only when it is non-null - so the wire
            // carries {"method":"NewScenario"} with the key ABSENT (the public contract's
            // x-stpEvents says the same). They must not depend on params in any way: until
            // STP-1067 the "no params, return" guard below sat in front of them, and
            // OnNewScenario, OnInkProcessed and OnSpeechDiscarded never fired against a real
            // engine. {} and null are accepted too.
            Action parameterless = method switch
            {
                "SketchIntegrated" => () => OnSketchIntegrated?.Invoke(),
                "SketchDiscarded" => () => OnSketchDiscarded?.Invoke(),
                "SpeechIntegrated" => () => OnSpeechIntegrated?.Invoke(),
                "SpeechDiscarded" => () => OnSpeechDiscarded?.Invoke(),
                "InkProcessed" => () => OnInkProcessed?.Invoke(),
                "NewScenario" => () => OnNewScenario?.Invoke(),
                "Shutdown" => () => OnShutdown?.Invoke(),
                _ => null,
            };
            if (parameterless != null)
            {
                parameterless();
                return;
            }

            Action<JToken> handler = method switch
            {
                "SymbolAdded" => HandleSymbolAdded,
                "SymbolModified" => HandleSymbolModified,
                "SymbolDeleted" => HandleSymbolDeleted,
                "SymbolReport" => HandleSymbolReport,
                "SymbolEdited" => HandleSymbolEdited,
                "TaskAdded" => HandleTaskAdded,
                "TaskModified" => HandleTaskModified,
                "TaskDeleted" => HandleTaskDeleted,
                "TaskOrgAdded" => HandleTaskOrgAdded,
                "TaskOrgModified" => HandleTaskOrgModified,
                "TaskOrgDeleted" => HandleTaskOrgDeleted,
                "TaskOrgUnitAdded" => HandleTaskOrgUnitAdded,
                "TaskOrgUnitModified" => HandleTaskOrgUnitModified,
                "TaskOrgUnitDeleted" => HandleTaskOrgUnitDeleted,
                "TaskOrgRelationshipAdded" => HandleTaskOrgRelationshipAdded,
                "TaskOrgRelationshipModified" => HandleTaskOrgRelationshipModified,
                "TaskOrgRelationshipDeleted" => HandleTaskOrgRelationshipDeleted,
                "TaskOrgSwitched" => HandleTaskOrgSwitched,
                "CoaAdded" => HandleCoaAdded,
                "CoaModified" => HandleCoaModified,
                "CoaDeleted" => HandleCoaDeleted,
                "CoaSwitched" => HandleCoaSwitched,
                "RoleSwitched" => HandleRoleSwitched,
                "AutoTaskingSwitched" => HandleAutoTaskingSwitched,
                "StpMessage" => HandleStpMessage,
                "Command" => HandleCommand,
                "MapOperation" => HandleMapOperation,
                "SpeechRecognized" => HandleSpeechRecognized,
                "SpeechParsed" => HandleSpeechParsed,
                "AudioCapture" => HandleAudioCapture,
                "Listen" => HandleListen,
                "SketchRecognized" => HandleSketchRecognized,
                "PenDown" => HandlePenDown,
                "PenUp" => HandlePenUp,
                "TaskEventAdded" => HandleTaskEventAdded,
                "TaskEventModified" => HandleTaskEventModified,
                "BatchStarted" => HandleBatchStarted,
                "BatchEnded" => HandleBatchEnded,
                "PlanViewAdded" => HandlePlanViewAdded,
                "PlanViewModified" => HandlePlanViewModified,
                "PlanViewDeleted" => HandlePlanViewDeleted,
                "SharedViewChanged" => HandleSharedViewChanged,
                "PhaseAdded" => p => HandlePhase(p, (poid, phase, isUndo, batchId) => OnPhaseAdded?.Invoke(poid, phase, isUndo, batchId)),
                "PhaseModified" => p => HandlePhase(p, (poid, phase, isUndo, batchId) => OnPhaseModified?.Invoke(poid, phase, isUndo, batchId)),
                "PhaseDeleted" => HandlePhaseDeleted,
                "NamingChanged" => HandleNamingChanged,
                _ => null,
            };
            if (handler == null)
            {
                Log(StpMessageLevel.Debug, $"Unhandled method: {method}");
                return;
            }

            // Every remaining event carries a payload. One that arrives without it cannot be
            // dispatched - but say so, as every other discard here does, rather than vanish.
            var p = msg["params"];
            if (p == null || p.Type == JTokenType.Null)
            {
                ReportDrop(method, "params was missing");
                return;
            }

            // A task history entry is strings throughout (utc, edited, deleted, text, detail), and
            // JObject.Parse above turns any ISO-8601-looking string into a DateTime, which ToObject
            // then renders back in the current culture. Read these payloads verbatim instead, so the
            // entry carries exactly what the engine sent (a comment that looks like a date included).
            // A saved view's filter is free-form JSON, and its written time a string: read them verbatim too.
            // A phase's name, description and extensions are free text; a naming notice is strings throughout (stamps, words,
            // rows): verbatim as well.
            if (method == "TaskEventAdded" || method == "TaskEventModified"
                || method == "PlanViewAdded" || method == "PlanViewModified" || method == "SharedViewChanged"
                || method == "PhaseAdded" || method == "PhaseModified"
                || method == "NamingChanged")
                p = ParseVerbatim(json)["params"];

            handler(p);
        }
        catch (Exception ex)
        {
            Log(StpMessageLevel.Error, $"Error handling message: {ex.Message}");
        }
    }

    #endregion

    #region Event Handlers

    private void HandleSymbolAdded(JToken p)
    {
        var alternates = p["alternates"]?.ToObject<List<StpSymbol>>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (alternates == null || alternates.Count == 0)
        {
            Dropped("alternates was missing or empty");
            return;
        }

        var primary = alternates[0];
        if (alternates.Count > 1)
            primary.Alternates = alternates.Skip(1).Cast<StpItem>().ToList();

        OnSymbolAdded?.Invoke(primary.Poid, primary, isUndo);

        OnSymbolAddedExt?.Invoke(primary.Poid, primary, isUndo, BatchIdOf(p));
    }

    private void HandleSymbolModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var symbol = p["symbol"]?.ToObject<StpSymbol>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null || symbol == null)
        {
            Dropped("poid was missing or symbol was missing");
            return;
        }

        OnSymbolModified?.Invoke(poid, symbol, isUndo);

        OnSymbolModifiedExt?.Invoke(poid, symbol, isUndo, BatchIdOf(p));
    }

    private void HandleSymbolDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnSymbolDeleted?.Invoke(poid, isUndo);

        OnSymbolDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleSymbolReport(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var symbol = p["symbol"]?.ToObject<StpSymbol>();
        if (poid == null || symbol == null)
        {
            Dropped("poid was missing or symbol was missing");
            return;
        }

        OnSymbolReport?.Invoke(poid, symbol);
    }

    private void HandleSymbolEdited(JToken p)
    {
        string operation = p["operation"]?.ToString();
        var location = p["location"]?.ToObject<Location>();

        OnSymbolEdited?.Invoke(operation, location);

        var properties = p["properties"]?.ToObject<Dictionary<string, string>>();
        OnSymbolEditedExt?.Invoke(operation, location, properties);
    }

    private void HandleTaskAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var alternates = p["alternates"]?.ToObject<List<StpTask>>();
        var taskPoids = p["taskPoids"]?.ToObject<List<string>>() ?? new List<string>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (alternates == null || alternates.Count == 0)
        {
            Dropped("alternates was missing or empty");
            return;
        }

        var primary = alternates[0];
        if (alternates.Count > 1)
            primary.Alternates = alternates.Skip(1).Cast<StpItem>().ToList();

        OnTaskAdded?.Invoke(poid ?? primary.Poid, primary, taskPoids, isUndo);

        OnTaskAddedExt?.Invoke(poid ?? primary.Poid, primary, taskPoids, isUndo, BatchIdOf(p));
    }

    private void HandleTaskModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var alternates = p["alternates"]?.ToObject<List<StpTask>>();
        var taskPoids = p["taskPoids"]?.ToObject<List<string>>() ?? new List<string>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (alternates == null || alternates.Count == 0)
        {
            Dropped("alternates was missing or empty");
            return;
        }

        var primary = alternates[0];
        if (alternates.Count > 1)
            primary.Alternates = alternates.Skip(1).Cast<StpItem>().ToList();

        OnTaskModified?.Invoke(poid ?? primary.Poid, primary, taskPoids, isUndo);

        OnTaskModifiedExt?.Invoke(poid ?? primary.Poid, primary, taskPoids, isUndo, BatchIdOf(p));
    }

    private void HandleTaskDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnTaskDeleted?.Invoke(poid, isUndo);

        OnTaskDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var taskOrg = p["taskOrg"]?.ToObject<StpTaskOrg>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (taskOrg == null)
        {
            Dropped("taskOrg was missing");
            return;
        }

        OnTaskOrgAdded?.Invoke(poid ?? taskOrg.Poid, taskOrg, isUndo);

        OnTaskOrgAddedExt?.Invoke(poid ?? taskOrg.Poid, taskOrg, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var taskOrg = p["taskOrg"]?.ToObject<StpTaskOrg>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null || taskOrg == null)
        {
            Dropped("poid was missing or taskOrg was missing");
            return;
        }

        OnTaskOrgModified?.Invoke(poid, taskOrg, isUndo);

        OnTaskOrgModifiedExt?.Invoke(poid, taskOrg, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnTaskOrgDeleted?.Invoke(poid, isUndo);

        OnTaskOrgDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgUnitAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var unit = p["toUnit"]?.ToObject<StpTaskOrgUnit>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (unit == null)
        {
            Dropped("unit was missing");
            return;
        }

        OnTaskOrgUnitAdded?.Invoke(poid ?? unit.Poid, unit, isUndo);

        OnTaskOrgUnitAddedExt?.Invoke(poid ?? unit.Poid, unit, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgUnitModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var unit = p["toUnit"]?.ToObject<StpTaskOrgUnit>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null || unit == null)
        {
            Dropped("poid was missing or unit was missing");
            return;
        }

        OnTaskOrgUnitModified?.Invoke(poid, unit, isUndo);

        OnTaskOrgUnitModifiedExt?.Invoke(poid, unit, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgUnitDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnTaskOrgUnitDeleted?.Invoke(poid, isUndo);

        OnTaskOrgUnitDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgRelationshipAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var rel = p["toRelationship"]?.ToObject<StpTaskOrgRelationship>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (rel == null)
        {
            Dropped("rel was missing");
            return;
        }

        OnTaskOrgRelationshipAdded?.Invoke(poid ?? rel.Poid, rel, isUndo);

        OnTaskOrgRelationshipAddedExt?.Invoke(poid ?? rel.Poid, rel, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgRelationshipModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var rel = p["toRelationship"]?.ToObject<StpTaskOrgRelationship>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null || rel == null)
        {
            Dropped("poid was missing or rel was missing");
            return;
        }

        OnTaskOrgRelationshipModified?.Invoke(poid, rel, isUndo);

        OnTaskOrgRelationshipModifiedExt?.Invoke(poid, rel, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgRelationshipDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnTaskOrgRelationshipDeleted?.Invoke(poid, isUndo);

        OnTaskOrgRelationshipDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleTaskOrgSwitched(JToken p)
    {
        var taskOrg = p["taskOrg"]?.ToObject<StpTaskOrg>();
        OnTaskOrgSwitched?.Invoke(taskOrg);
    }

    private void HandleCoaAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var coa = p["coa"]?.ToObject<StpCoa>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (coa == null)
        {
            Dropped("coa was missing");
            return;
        }

        OnCoaAdded?.Invoke(poid ?? coa.Poid, coa, isUndo);

        OnCoaAddedExt?.Invoke(poid ?? coa.Poid, coa, isUndo, BatchIdOf(p));
    }

    private void HandleCoaModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var coa = p["coa"]?.ToObject<StpCoa>();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null || coa == null)
        {
            Dropped("poid was missing or coa was missing");
            return;
        }

        OnCoaModified?.Invoke(poid, coa, isUndo);

        OnCoaModifiedExt?.Invoke(poid, coa, isUndo, BatchIdOf(p));
    }

    private void HandleCoaDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        bool isUndo = p["isUndo"]?.Value<bool>() ?? false;
        if (poid == null)
        {
            Dropped("poid was missing");
            return;
        }

        OnCoaDeleted?.Invoke(poid, isUndo);

        OnCoaDeletedExt?.Invoke(poid, isUndo, BatchIdOf(p));
    }

    private void HandleCoaSwitched(JToken p)
    {
        var coa = p["coa"]?.ToObject<StpCoa>();
        OnCoaSwitched?.Invoke(coa);
    }

    private void HandleRoleSwitched(JToken p)
    {
        string role = p["role"]?.ToString();
        OnRoleSwitched?.Invoke(role);
    }

    private void HandleAutoTaskingSwitched(JToken p)
    {
        bool isEnabled = p["isEnabled"]?.Value<bool>() ?? false;
        OnAutoTaskingSwitched?.Invoke(isEnabled);
    }

    private void HandleStpMessage(JToken p)
    {
        string message = p["message"]?.ToString();
        var level = p["level"]?.ToObject<StpMessageLevel>() ?? StpMessageLevel.Info;
        OnStpMessage?.Invoke(level, message);
    }

    private void HandleCommand(JToken p)
    {
        string operation = p["operation"]?.ToString();
        var location = p["location"]?.ToObject<Location>();

        OnCommand?.Invoke(operation, location);

        var properties = p["properties"]?.ToObject<Dictionary<string, string>>();
        OnCommandExt?.Invoke(operation, location, properties);
    }

    private void HandleMapOperation(JToken p)
    {
        string operation = p["operation"]?.ToString();
        var location = p["location"]?.ToObject<Location>();

        OnMapOperation?.Invoke(operation, location);

        var properties = p["properties"]?.ToObject<Dictionary<string, string>>();
        OnMapOperationExt?.Invoke(operation, location, properties);
    }

    private void HandleSpeechRecognized(JToken p)
    {
        var phrases = p["phrases"]?.ToObject<List<string>>();
        if (phrases == null)
        {
            Dropped("phrases was missing");
            return;
        }

        OnSpeechRecognized?.Invoke(phrases);
    }

    private void HandleSpeechParsed(JToken p)
    {
        var parsedAlternates = p["alternates"]?.ToObject<List<SpeechRecoItem>>();
        if (parsedAlternates == null)
        {
            Dropped("parsedAlternates was missing");
            return;
        }

        OnSpeechParsed?.Invoke(parsedAlternates);
    }

    private void HandleAudioCapture(JToken p)
    {
        bool isListening = p["isListening"]?.Value<bool>() ?? false;
        OnListeningStateChanged?.Invoke(isListening);
    }

    private void HandleListen(JToken p)
    {
        var auth = p["auth"]?.ToObject<Auth>();
        var mode = p["mode"]?.ToObject<ListenMode>() ?? ListenMode.off;
        var time = p["time"]?.ToObject<DateTime>() ?? DateTime.UtcNow;
        OnListen?.Invoke(auth, mode, time);
    }

    private void HandleSketchRecognized(JToken p)
    {
        var sketchList = p["sketchList"]?.ToObject<List<SketchRecoResult>>();
        if (sketchList == null)
        {
            Dropped("sketchList was missing");
            return;
        }

        OnSketchRecognized?.Invoke(sketchList);
    }

    private void HandlePenDown(JToken p)
    {
        var time = p["time"]?.ToObject<DateTime>() ?? DateTime.UtcNow;
        var coord = p["coord"]?.ToObject<LatLon>();
        OnPenDown?.Invoke(time, coord);
    }

    private void HandlePenUp(JToken p)
    {
        var time = p["time"]?.ToObject<DateTime>() ?? DateTime.UtcNow;
        var coord = p["coord"]?.ToObject<LatLon>();
        OnPenUp?.Invoke(time, coord);
    }

    private void HandleTaskEventAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var entry = p["entry"]?.ToObject<TaskHistoryEntry>();
        if (poid == null || entry == null)
        {
            Dropped("poid was missing or entry was missing");
            return;
        }

        OnTaskEventAdded?.Invoke(poid, entry, BatchIdOf(p));
    }

    private void HandleTaskEventModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var entry = p["entry"]?.ToObject<TaskHistoryEntry>();
        if (poid == null || entry == null)
        {
            Dropped("poid was missing or entry was missing");
            return;
        }

        OnTaskEventModified?.Invoke(poid, entry, BatchIdOf(p));
    }

    private void HandleBatchStarted(JToken p)
    {
        string batchId = BatchIdOf(p);
        if (batchId == null)
        {
            Dropped("batchId was missing");
            return;
        }

        string kind = p["kind"]?.ToString();
        int expected = p["expected"]?.Type == JTokenType.Integer ? p["expected"].Value<int>() : -1;
        bool isOwn = p["isOwn"]?.Type == JTokenType.Boolean && p["isOwn"].Value<bool>();
        string origin = p["origin"]?.ToString();
        OnBatchStarted?.Invoke(batchId, kind, expected, isOwn, origin);
    }

    private void HandleBatchEnded(JToken p)
    {
        string batchId = BatchIdOf(p);
        if (batchId == null)
        {
            Dropped("batchId was missing");
            return;
        }

        string kind = p["kind"]?.ToString();
        string status = p["status"]?.ToString();
        int informs = p["informs"]?.Type == JTokenType.Integer ? p["informs"].Value<int>() : 0;
        bool isOwn = p["isOwn"]?.Type == JTokenType.Boolean && p["isOwn"].Value<bool>();
        string origin = p["origin"]?.ToString();
        OnBatchEnded?.Invoke(batchId, kind, status, informs, isOwn, origin);
    }

    private static SavedView ViewOf(JToken p)
    {
        var v = p["view"];
        return v == null || v.Type != JTokenType.Object ? null : v.ToObject<SavedView>();
    }

    private static bool IsUndoOf(JToken p) => p["isUndo"]?.Type == JTokenType.Boolean && p["isUndo"].Value<bool>();

    private void HandlePlanViewAdded(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var view = ViewOf(p);
        if (string.IsNullOrEmpty(poid) || view == null)
        {
            Dropped("poid was missing or view was missing");
            return;
        }

        OnPlanViewAdded?.Invoke(poid, view, IsUndoOf(p), BatchIdOf(p));
    }

    private void HandlePlanViewModified(JToken p)
    {
        string poid = p["poid"]?.ToString();
        var view = ViewOf(p);
        if (string.IsNullOrEmpty(poid) || view == null)
        {
            Dropped("poid was missing or view was missing");
            return;
        }

        OnPlanViewModified?.Invoke(poid, view, IsUndoOf(p), BatchIdOf(p));
    }

    private void HandlePlanViewDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        if (string.IsNullOrEmpty(poid))
        {
            Dropped("poid was missing");
            return;
        }

        OnPlanViewDeleted?.Invoke(poid, IsUndoOf(p), BatchIdOf(p));
    }

    private void HandleSharedViewChanged(JToken p)
    {
        string action = p["action"]?.ToString();
        string id = p["id"]?.ToString();
        if (string.IsNullOrEmpty(action) || string.IsNullOrEmpty(id))
        {
            Dropped("action was missing or id was missing");
            return;
        }

        // view is null for a delete.
        OnSharedViewChanged?.Invoke(action, id, ViewOf(p));
    }

    private void HandlePhase(JToken p, Action<string, StpPhase, bool, string> raise)
    {
        string poid = p["poid"]?.ToString();
        if (string.IsNullOrEmpty(poid) || p["phase"] is not JObject phase)
        {
            Dropped("poid was missing or phase was missing");
            return;
        }

        raise(poid, phase.ToObject<StpPhase>(), IsUndoOf(p), BatchIdOf(p));
    }

    private void HandlePhaseDeleted(JToken p)
    {
        string poid = p["poid"]?.ToString();
        if (string.IsNullOrEmpty(poid))
        {
            Dropped("poid was missing");
            return;
        }

        OnPhaseDeleted?.Invoke(poid, IsUndoOf(p), BatchIdOf(p));
    }

    private void HandleNamingChanged(JToken p)
    {
        // params are the notice itself.
        if (p is not JObject o || string.IsNullOrEmpty(o["stamp"]?.ToString()))
        {
            Dropped("params was not a naming notice or stamp was missing");
            return;
        }

        OnNamingChanged?.Invoke(o.ToObject<NamingNotice>(new JsonSerializer { DateParseHandling = DateParseHandling.None }));
    }

    #endregion

    #region Utility

    /// <summary>
    /// The trailing batchId an object event carries (contract 0.9.11, STP-1265): the batch it
    /// arrived in, or null outside one - and null too from an engine that predates batches and
    /// omits the key.
    /// </summary>
    private static string BatchIdOf(JToken p)
    {
        var token = p?["batchId"];
        return token == null || token.Type == JTokenType.Null ? null : token.ToString();
    }

    private static JObject ParseVerbatim(string json)
    {
        using var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private int NextCookie() => Interlocked.Increment(ref _cookie);

    /// <summary>
    /// Report an engine message that a handler could not use, and is discarding.
    /// </summary>
    /// <remarks>
    /// These paths used to return in silence. The engine and this SDK version
    /// independently, so a payload this build does not understand is an ordinary
    /// event rather than an impossible one - and when it happens, the symptom a
    /// consumer sees is an action that simply never arrives. That is very hard to
    /// trace from the outside, which is exactly what happened with the enum
    /// forward-compatibility defect: a TaskAdded stopped being dispatched and
    /// nothing anywhere said so.
    ///
    /// Warning rather than Error: version skew is expected in a distributed
    /// deployment, and drowning the consumer in errors for it would be its own
    /// kind of unusable.
    ///
    /// CallerMemberName supplies the handler, so the message names the event
    /// that was lost without anyone having to keep a string in sync.
    /// </remarks>
    private void Dropped(string reason, [CallerMemberName] string handler = "")
        => ReportDrop(handler, reason);

    /// <summary>
    /// <see cref="Dropped"/> for a caller that is not the handler - the dispatcher, which names
    /// the event itself rather than passing caller information explicitly.
    /// </summary>
    private void ReportDrop(string handler, string reason)
    {
        Log(StpMessageLevel.Warning,
            $"{handler}: discarded an engine message - {reason}. " +
            "This usually means the engine sent a shape or value this SDK build does not understand.");
    }

    private void Log(StpMessageLevel level, string message)
    {
        OnStpMessage?.Invoke(level, message);
    }

    /// <summary>
    /// Wraps text as a single recognition item. Despite the name it performs NO transcription:
    /// numbers and letters are passed through verbatim. The phonetic/number conversion described in
    /// the engine documentation ("A 3 1" -> "alpha three one") happens SERVER-side, so use
    /// <see cref="SendSimulatedSpeechRecognition(string, DateTime?)"/> to get it. No path in this
    /// SDK calls this method any more; it is retained for source compatibility.
    /// </summary>
    public List<SpeechRecoItem> ConvertToTranscription(string typedInput)
    {
        if (string.IsNullOrWhiteSpace(typedInput))
            return new List<SpeechRecoItem>();

        return new List<SpeechRecoItem>
        {
            new SpeechRecoItem(typedInput, 1.0)
        };
    }

    public void Dispose()
    {
        _connector.OnMessage -= HandleMessage;
        _connector?.Dispose();
    }

    #endregion
}
