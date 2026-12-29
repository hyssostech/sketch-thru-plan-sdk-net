#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace StpSDK;

/// <summary>A filter that is not valid JSON, not a filter, or does not validate.</summary>
public class StpFilterException : Exception
{
    /// <summary>Makes one with what is wrong. An app shows the words; it must not compare them.</summary>
    /// <param name="message">What is wrong with the filter</param>
    public StpFilterException(string message) : base(message) { }
}

/// <summary>
/// STP-2103. How the filter classes read JSON values: as sdk-js does (src/filters/values.ts), so that what one SDK reads or
/// refuses the other does too.
/// </summary>
internal static class StpFilterValues
{
    private const int MaxDepth = 1000;

    /// <summary>A JSON resource of this assembly's filter tables.</summary>
    public static JObject Embedded(string file)
    {
        using var stream = typeof(StpFilterValues).Assembly.GetManifestResourceStream("StpSDK.Filters." + file)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return (JObject)Parse(reader.ReadToEnd());
    }

    /// <summary>One JSON value and nothing after it; text that looks like a date stays the text it is.</summary>
    /// <exception cref="JsonException">When it is not JSON</exception>
    public static JToken Parse(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json))
        {
            DateParseHandling = DateParseHandling.None,
            FloatParseHandling = FloatParseHandling.Double,
            MaxDepth = MaxDepth,
        };
        var token = JToken.ReadFrom(reader);
        while (reader.Read())
        {
            if (reader.TokenType != JsonToken.Comment)
                throw new JsonReaderException("Additional text found after the JSON value.");
        }
        return token;
    }

    /// <summary>The field, or null when the object does not have it. One that is there and null is a token of its own.</summary>
    public static JToken? Get(JObject o, string name) => o[name] is { Type: not JTokenType.Undefined } value ? value : null;

    /// <summary>True when the field is there and not null.</summary>
    public static bool IsSet(JToken? value) => value is { Type: not (JTokenType.Null or JTokenType.Undefined) };

    /// <summary>A scalar as text (true is "True"); null when it is absent or null.</summary>
    /// <exception cref="StpFilterException">When it is an object or a list</exception>
    public static string? ToText(JToken? value)
    {
        if (!IsSet(value)) return null;
        switch (value!.Type)
        {
            case JTokenType.String: return (string?)value;
            case JTokenType.Boolean: return (bool)value ? "True" : "False";
            case JTokenType.Integer:
            case JTokenType.Float: return NumberText(ToNumber(value));
        }
        if (value is not JValue) throw new StpFilterException(StpFilterTexts.NotText);
        // A date or a GUID a reader made of the text: the text JSON has for it.
        var written = Parse(value.ToString(Formatting.None));
        return written.Type == JTokenType.String ? (string?)written : written.ToString(Formatting.None);
    }

    /// <summary>A token as a message names it.</summary>
    public static string Shown(JToken? value) =>
        value is JContainer ? value.ToString(Formatting.None) : ToText(value) ?? "";

    /// <summary>True or false; null when it is absent or null.</summary>
    /// <exception cref="StpFilterException">When it is neither</exception>
    public static bool? ToBool(JToken? value)
    {
        if (!IsSet(value)) return null;
        switch (value!.Type)
        {
            case JTokenType.Boolean: return (bool)value;
            case JTokenType.Integer:
            case JTokenType.Float: return ToNumber(value) != 0;
            case JTokenType.String:
                string word = ((string)value!).Trim().ToLowerInvariant();
                if (word is "true" or "false") return word == "true";
                break;
        }
        throw new StpFilterException(StpFilterTexts.NotTrueOrFalse);
    }

    /// <summary>A number token as a double, the one kind of number JSON has in JavaScript.</summary>
    public static double ToNumber(JToken value) => ((JValue)value).Value is BigInteger big
        ? (double)big
        : Convert.ToDouble(((JValue)value).Value, CultureInfo.InvariantCulture);

    /// <summary>The number as JavaScript writes it: the fewest digits that read back as it, plain from 1e-6 up to 1e21.</summary>
    public static string NumberText(double n)
    {
        if (n == 0) return "0";
        if (double.IsNaN(n) || double.IsInfinity(n)) return n.ToString(CultureInfo.InvariantCulture);
        string shortest = "";
        for (int decimals = 0; decimals <= 16; decimals++)
        {
            shortest = Math.Abs(n).ToString("E" + decimals, CultureInfo.InvariantCulture);
            if (double.TryParse(shortest, NumberStyles.Float, CultureInfo.InvariantCulture, out double back) && back == Math.Abs(n))
                break;
        }
        int e = shortest.IndexOf('E');
        string digits = shortest.Substring(0, e).Replace(".", "").TrimEnd('0');
        int point = int.Parse(shortest.Substring(e + 1), CultureInfo.InvariantCulture) + 1; // digits before the point
        string text;
        if (point > 21 || point <= -6)
            text = digits.Substring(0, 1) + (digits.Length > 1 ? "." + digits.Substring(1) : "")
                + (point > 0 ? "e+" : "e-") + Math.Abs(point - 1).ToString(CultureInfo.InvariantCulture);
        else if (point <= 0)
            text = "0." + new string('0', -point) + digits;
        else if (digits.Length <= point)
            text = digits.PadRight(point, '0');
        else
            text = digits.Insert(point, ".");
        return n < 0 ? "-" + text : text;
    }

    /// <summary>Each once, in ordinal order, as STP sorts, whatever the language.</summary>
    public static IReadOnlyList<string> SortedSet(IEnumerable<string> values) =>
        values.Distinct(StringComparer.Ordinal).OrderBy(v => v, StringComparer.Ordinal).ToList().AsReadOnly();
}
