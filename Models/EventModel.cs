using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace EventManagerHybridApp.Models;

public static class EventModel
{
    public static object? FindValue(
        Dictionary<string, object> data,
        params string[] keys)
    {
        if (data == null || keys == null)
            return null;

        foreach (string key in keys)
        {
            object? value = FindRecursive(data, key);

            if (value != null)
                return value;
        }

        return null;
    }

    public static string GetString(
        Dictionary<string, object> data,
        string[] keys,
        string defaultValue = "")
    {
        object? value = FindValue(data, keys);

        if (value == null)
            return defaultValue;

        string result = ReadValue(value);

        return string.IsNullOrWhiteSpace(result)
            ? defaultValue
            : result;
    }

    private static object? FindRecursive(object? source, string key)
    {
        if (source == null)
            return null;

        if (source is JsonElement json)
        {
            if (json.ValueKind != JsonValueKind.Object)
                return null;

            foreach (JsonProperty property in json.EnumerateObject())
            {
                if (string.Equals(
                    property.Name,
                    key,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }
            }

            foreach (JsonProperty property in json.EnumerateObject())
            {
                object? result = FindRecursive(property.Value, key);

                if (result != null)
                    return result;
            }

            return null;
        }

        if (source is IDictionary<string, object> dictionary)
        {
            foreach (var item in dictionary)
            {
                if (string.Equals(
                    item.Key,
                    key,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return item.Value;
                }
            }

            foreach (var item in dictionary)
            {
                object? result = FindRecursive(item.Value, key);

                if (result != null)
                    return result;
            }
        }

        return null;
    }

    private static string ReadValue(object value)
    {
        if (value is JsonElement json)
            return ReadJsonValue(json);

        if (value is IDictionary<string, object> dictionary)
        {
            foreach (string key in new[]
            {
                "stringValue",
                "integerValue",
                "doubleValue",
                "booleanValue",
                "timestampValue"
            })
            {
                if (dictionary.TryGetValue(key, out object? nested)
                    && nested != null)
                {
                    return ReadValue(nested);
                }
            }

            return "";
        }

        if (value is DateTime dateTime)
        {
            return dateTime.ToLocalTime()
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.LocalDateTime
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        if (value is bool boolean)
            return boolean ? "true" : "false";

        var toDateTime = value.GetType()
            .GetMethod("ToDateTime", Type.EmptyTypes);

        if (toDateTime?.Invoke(value, null) is DateTime timestamp)
        {
            return timestamp.ToLocalTime()
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture)
            ?? "";
    }

    private static string ReadJsonValue(JsonElement json)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.String:
                return json.GetString() ?? "";

            case JsonValueKind.Number:
                return json.ToString();

            case JsonValueKind.True:
                return "true";

            case JsonValueKind.False:
                return "false";

            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return "";

            case JsonValueKind.Object:
                foreach (string key in new[]
                {
                    "stringValue",
                    "integerValue",
                    "doubleValue",
                    "booleanValue",
                    "timestampValue"
                })
                {
                    if (TryGetJsonPropertyIgnoreCase(
                        json,
                        key,
                        out JsonElement nested))
                    {
                        return ReadJsonValue(nested);
                    }
                }

                return "";

            default:
                return json.ToString();
        }
    }

    private static bool TryGetJsonPropertyIgnoreCase(
        JsonElement element,
        string key,
        out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (string.Equals(
                    property.Name,
                    key,
                    StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
