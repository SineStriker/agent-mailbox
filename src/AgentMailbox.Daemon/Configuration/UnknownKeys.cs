using System.Reflection;

using Tomlyn;
using Tomlyn.Model;
using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// Detects keys of the configuration file that no setting uses, for example a misspelled key.
/// </summary>
/// <remarks>
/// An unknown key produces a warning rather than an error, therefore a configuration written for a newer daemon still loads.
/// </remarks>
internal static class UnknownKeys
{
    /// <summary>
    /// Returns the unknown keys of <paramref name="text"/> as dotted paths, for example <c>root[1].pth</c>.
    /// </summary>
    public static IReadOnlyList<string> Find(string text)
    {
        TomlTable? table = TomlSerializer.Deserialize(text, DaemonTomlContext.Default.TomlTable);
        var unknown = new List<string>();
        if (table is not null)
        {
            Collect(table, typeof(DaemonConfigFile), "", unknown);
        }

        return unknown;
    }

    private static void Collect(TomlTable table, Type type, string prefix, List<string> unknown)
    {
        Dictionary<string, PropertyInfo> known = Properties(type);
        foreach ((string key, object value) in table)
        {
            if (!known.TryGetValue(key, out PropertyInfo? property))
            {
                unknown.Add(prefix + key);
                continue;
            }

            Type? nested = Nested(property.PropertyType);
            switch (value)
            {
                case TomlTable child when nested is not null:
                    Collect(child, nested, $"{prefix}{key}.", unknown);
                    break;
                case TomlTableArray children when nested is not null:
                    for (int i = 0; i < children.Count; i++)
                    {
                        Collect(children[i], nested, $"{prefix}{key}[{i + 1}].", unknown);
                    }

                    break;
            }
        }
    }

    private static Dictionary<string, PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<TomlPropertyNameAttribute>() is not null)
            .ToDictionary(p => p.GetCustomAttribute<TomlPropertyNameAttribute>()!.Name, StringComparer.Ordinal);

    /// <summary>
    /// Returns the configuration type of a nested table or array of tables, or <see langword="null"/> for a value.
    /// </summary>
    private static Type? Nested(Type type)
    {
        Type element = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>) ? type.GetGenericArguments()[0] : type;
        return element.Namespace == typeof(UnknownKeys).Namespace && element.IsClass ? element : null;
    }
}
