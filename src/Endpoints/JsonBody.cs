using System.Text.Json;

namespace EigenfocusApi.Endpoints;

/// <summary>
/// Shared helpers for reading values out of a request body parsed as a <see cref="JsonElement"/>.
/// Used by every partial-update / write endpoint so absent fields stay distinguishable from explicit null.
/// </summary>
internal static class JsonBody
{
    /// <summary>Returns <c>true</c> and the value when <paramref name="name"/> is present on the object.</summary>
    public static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.Ordinal))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <summary>Reads a present string (or null) property. Returns <c>false</c> when the key is absent.</summary>
    public static bool TryGetString(JsonElement obj, string name, out string? value)
    {
        if (TryGetProperty(obj, name, out var prop))
        {
            value = prop.ValueKind == JsonValueKind.Null ? null : prop.GetString();
            return true;
        }
        value = null;
        return false;
    }

    /// <summary>Reads a string or null from an element. Returns <c>false</c> for any other kind.</summary>
    public static bool TryReadString(JsonElement el, out string? value)
    {
        if (el.ValueKind == JsonValueKind.Null) { value = null; return true; }
        if (el.ValueKind == JsonValueKind.String) { value = el.GetString(); return true; }
        value = null;
        return false;
    }

    /// <summary>Reads a present numeric (or null) property. Returns <c>false</c> when the key is absent.</summary>
    public static bool TryGetLong(JsonElement obj, string name, out long? value)
    {
        if (TryGetProperty(obj, name, out var prop))
            return TryReadLong(prop, out value);
        value = null;
        return false;
    }

    /// <summary>Reads a number or null from an element. Returns <c>false</c> for any other kind.</summary>
    public static bool TryReadLong(JsonElement el, out long? value)
    {
        if (el.ValueKind == JsonValueKind.Null) { value = null; return true; }
        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n)) { value = n; return true; }
        value = null;
        return false;
    }

    /// <summary>Reads a present boolean (or null) property. Returns <c>false</c> when the key is absent.</summary>
    public static bool TryGetBool(JsonElement obj, string name, out bool? value)
    {
        if (TryGetProperty(obj, name, out var prop))
            return TryReadBool(prop, out value);
        value = null;
        return false;
    }

    /// <summary>Reads a boolean or null from an element. Returns <c>false</c> for any other kind.</summary>
    public static bool TryReadBool(JsonElement el, out bool? value)
    {
        if (el.ValueKind == JsonValueKind.Null) { value = null; return true; }
        if (el.ValueKind == JsonValueKind.True) { value = true; return true; }
        if (el.ValueKind == JsonValueKind.False) { value = false; return true; }
        value = null;
        return false;
    }

    /// <summary>Reads a present ISO-date string (or null) property. Returns <c>false</c> when the key is absent.</summary>
    public static bool TryGetDate(JsonElement obj, string name, out DateTime? value)
    {
        if (TryGetProperty(obj, name, out var prop))
            return TryReadDate(prop, out value);
        value = null;
        return false;
    }

    /// <summary>Reads an ISO-date string or null from an element. Returns <c>false</c> for any other kind.</summary>
    public static bool TryReadDate(JsonElement el, out DateTime? value)
    {
        if (el.ValueKind == JsonValueKind.Null) { value = null; return true; }
        if (el.ValueKind == JsonValueKind.String
            && DateTime.TryParse(el.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var dt))
        {
            value = dt;
            return true;
        }
        value = null;
        return false;
    }
}
