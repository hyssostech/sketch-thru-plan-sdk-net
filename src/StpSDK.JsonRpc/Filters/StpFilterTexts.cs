#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace StpSDK;

/// <summary>
/// STP-2103. The sentences the filter classes give, each under the name sdk-js gives it (src/filters/stpfiltertexts.ts). The
/// words come from the pinned stp-filter-texts.json, never from here. They may change; an app must not compare them.
/// </summary>
internal static class StpFilterTexts
{
    private static readonly Lazy<Dictionary<string, string>> Templates =
        new(() => StpFilterValues.Embedded("stp-filter-texts.json").ToObject<Dictionary<string, string>>()!);

    // The sentence named as its member is, its {0} and {1} filled in one pass (some hold braces of their own).
    private static string Say(string? first = null, string? second = null, [CallerMemberName] string member = "") =>
        Regex.Replace(Templates.Value[char.ToLowerInvariant(member[0]) + member.Substring(1)], @"\{([01])\}",
            m => (m.Groups[1].Value == "0" ? first : second) ?? "");

    public static string Empty => Say();
    public static string NotJson(string why) => Say(why);
    public static string NotObject => Say();
    public static string NoOp => Say();
    public static string UnknownOp(string op) => Say(op);
    public static string NotNoArgument => Say();
    public static string BadValue => Say();
    public static string UnknownAttribute(string? name) => Say(name);
    public static string NoValues(string op, string? name) => Say(op, name);
    public static string NotAValue(string value, string name) => Say(value, name);
    public static string UnknownSlot(string? slot) => Say(slot);
    public static string SlotNotFor(string? slot, string name) => Say(slot, name);
    public static string SlotNoUnit(string? slot) => Say(slot);
    public static string DesignatorNotHere => Say();
    public static string RangeNotOrdered(string name) => Say(name);
    public static string RangeNoEnds(string name) => Say(name);
    public static string RangeBackwards(string name) => Say(name);
    public static string SubtreeBoth => Say();
    public static string SubtreeNoPoid => Say();
    public static string SubtreeBlank => Say();
    public static string NoArguments(string op) => Say(op);
    public static string NotText => Say();

    public static string PartNotJson(string why) => Say(why);
    public static string PartNotObject => Say();
    public static string PartNotValid(string why) => Say(why);
    public static string PartKind(string? kind) => Say(kind);
    public static string PartNeeds(string what) => Say(what);
    public static string ColumnNoValues => Say();
    public static string ColumnNoColumn => Say();
    public static string NotAPane(string? pane) => Say(pane);
    public static string SlotsNotARange(int from, int to) => Say(StpFilterValues.NumberText(from), StpFilterValues.NumberText(to));
    public static string NotWhole(string field) => Say(field);
    public static string NotTrueOrFalse => Say();
    public static string UnitsNone => Say();
    public static string UnitsBlank => Say();
    public static string UnitNotObject => Say();
    public static string TasksNoItems => Say();
    public static string TaskNotObject => Say();
    public static string HiddenNoIds => Say();
    public static string PhasesNoItems => Say();
    public static string PhasesNone => Say();
    public static string PhasesNoName => Say();
    public static string PhaseNotObject => Say();
    public static string IdsNone => Say();
    public static string IdsBlank => Say();
    public static string ConditionNoFilter => Say();
    public static string NoMode(string kind) => Say(kind);
    public static string NoFamilies(string kind) => Say(kind);
    public static string FamiliesNotAList(string value) => Say(value);
    public static string NotAMode(string mode) => Say(mode);

    public static string NoFilterNoParts => Say();
    public static string NoId => Say();
    public static string NoName => Say();
    public static string NamesPlanIds(IEnumerable<string> ids) => Say(string.Join(", ", ids));
    public static string CannotBeSaved(string? name, string why) => Say(name, why);
    public static string NotAFile => Say();
    public static string NotAFileBecause(string why) => Say(why);
    public static string NewerFile(string version) => Say(version);
    public static string NewerEntry(string version) => Say(version);
    public static string NotAFilter => Say();
    public static string VersionNotANumber => Say();
    public static string NoFilter => Say();
    public static string IdTwice => Say();
}
