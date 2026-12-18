using System.Text.Json;
using System.Text.Json.Serialization;

namespace Oxyn.Services.Styling;

/// <summary>
/// Dictionnaire clairsemé de valeurs de style : clé de propriété (voir <see cref="StyleCatalog"/>) vers valeur
/// (texte pour les couleurs, polices, choix et textes ; nombre ; booléen). Une clé absente veut dire « hérité ».
/// Sérialisé en JSON comme un simple objet <c>{ "card.cornerRadius": 12, "gauge.style": "Neon" }</c>.
/// Notifie chaque changement (le nom de la propriété notifiée est la clé ; null quand tout change).
/// </summary>
[JsonConverter(typeof(StyleValuesConverter))]
public sealed class StyleValues : ObservableSettings
{
    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

    public int Count => _values.Count;

    public IEnumerable<string> Keys => _values.Keys;

    public bool Has(string key) => _values.ContainsKey(key);

    /// <summary>Vrai si au moins une des clés données est présente.</summary>
    public bool HasAny(IEnumerable<string> keys) => keys.Any(_values.ContainsKey);

    /// <summary>Valeur brute (string, double ou bool), ou null si la clé est absente.</summary>
    public object? GetRaw(string key) => _values.GetValueOrDefault(key);

    public string? GetString(string key) => _values.GetValueOrDefault(key) as string;

    public double? GetNumber(string key) => _values.GetValueOrDefault(key) as double?;

    public bool? GetBool(string key) => _values.GetValueOrDefault(key) as bool?;

    /// <summary>Lecture typée : faux si la clé est absente ou si la valeur n'est pas du type demandé (les entiers sont lus comme des nombres).</summary>
    public bool TryGet<T>(string key, out T value)
    {
        if (_values.TryGetValue(key, out var raw))
        {
            if (raw is T typed) { value = typed; return true; }
            if (typeof(T) == typeof(int) && raw is double d && double.IsFinite(d)) { value = (T)(object)(int)Math.Round(d); return true; }
        }
        value = default!;
        return false;
    }

    /// <summary>Pose une valeur (texte, nombre ou booléen). Un entier ou un décimal est enregistré comme nombre.</summary>
    public void Set(string key, object value)
    {
        var normalized = value switch
        {
            string or bool or double => value,
            int i => (double)i,
            float f => (double)f,
            long l => (double)l,
            decimal m => (double)m,
            _ => throw new ArgumentException($"Type de valeur de style non pris en charge : {value.GetType().Name}", nameof(value))
        };
        if (_values.TryGetValue(key, out var current) && current.Equals(normalized)) return;
        _values[key] = normalized;
        Raise(key);
    }

    /// <summary>Retire la valeur : la propriété revient à celle du niveau supérieur. Vrai si elle existait.</summary>
    public bool Clear(string key)
    {
        if (!_values.Remove(key)) return false;
        Raise(key);
        return true;
    }

    /// <summary>Retire toutes les valeurs.</summary>
    public void ClearAll()
    {
        if (_values.Count == 0) return;
        _values.Clear();
        Raise(null);
    }

    /// <summary>Retire les valeurs dont la clé satisfait le filtre. Renvoie le nombre de valeurs retirées.</summary>
    public int ClearWhere(Func<string, bool> predicate)
    {
        var removed = _values.Keys.Where(predicate).ToList();
        foreach (var key in removed) _values.Remove(key);
        if (removed.Count > 0) Raise(null);
        return removed.Count;
    }

    /// <summary>Remplace le contenu par celui de <paramref name="other"/> (même instance conservée : les abonnés sont prévenus).</summary>
    public void CopyFrom(StyleValues? other)
    {
        var next = other is null ? new Dictionary<string, object>() : new Dictionary<string, object>(other._values);
        if (next.Count == _values.Count && next.All(p => _values.TryGetValue(p.Key, out var v) && v.Equals(p.Value))) return;
        _values.Clear();
        foreach (var pair in next) _values[pair.Key] = pair.Value;
        Raise(null);
    }

    /// <summary>Copie indépendante (aucun abonné copié).</summary>
    public StyleValues Clone()
    {
        var copy = new StyleValues();
        foreach (var pair in _values) copy._values[pair.Key] = pair.Value;
        return copy;
    }

    internal void SetSilently(string key, object value) => _values[key] = value;

    public bool ContentEquals(StyleValues? other)
        => other is not null && other._values.Count == _values.Count && _values.All(p => other._values.TryGetValue(p.Key, out var v) && v.Equals(p.Value));
}

/// <summary>Lecture et écriture JSON d'un <see cref="StyleValues"/> : un objet plat clé / valeur (texte, nombre ou booléen).</summary>
public sealed class StyleValuesConverter : JsonConverter<StyleValues>
{
    public override StyleValues Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var values = new StyleValues();
        if (reader.TokenType == JsonTokenType.Null) return values;
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return values; }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString() ?? "";
            reader.Read();
            switch (reader.TokenType)
            {
                case JsonTokenType.String: values.SetSilently(key, reader.GetString() ?? ""); break;
                case JsonTokenType.Number: values.SetSilently(key, reader.GetDouble()); break;
                case JsonTokenType.True: values.SetSilently(key, true); break;
                case JsonTokenType.False: values.SetSilently(key, false); break;
                default: reader.Skip(); break; // valeur d'un type inconnu : ignorée
            }
        }
        return values;
    }

    public override void Write(Utf8JsonWriter writer, StyleValues value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var key in value.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            switch (value.GetRaw(key))
            {
                case string s: writer.WriteString(key, s); break;
                case double d when double.IsFinite(d): writer.WriteNumber(key, d); break;
                case bool b: writer.WriteBoolean(key, b); break;
            }
        }
        writer.WriteEndObject();
    }
}
