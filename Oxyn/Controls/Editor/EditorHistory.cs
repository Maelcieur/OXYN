using System.Text.Json;
using Oxyn.Services;

namespace Oxyn.Controls.Editor;

/// <summary>
/// Instantané de l'état d'un widget édité : l'apparence du module en JSON (style, styles des éléments, positions, éléments ajoutés, carte) et
/// les valeurs des réglages propres du module stockés ailleurs (barres de capteurs, courbes, recherche…).
/// </summary>
public sealed class EditorSnapshot
{
    internal EditorSnapshot(string appearance, string? desktop, Dictionary<string, object> specific)
    {
        Appearance = appearance;
        Desktop = desktop;
        Specific = specific;
    }

    public string Appearance { get; }

    /// <summary>Apparence du module du bureau, gardée aussi quand le module de la Switch le suit (ses styles s'écrivent chez lui) ; sinon null.</summary>
    public string? Desktop { get; }

    public IReadOnlyDictionary<string, object> Specific { get; }

    public static EditorSnapshot Capture(InspectorSources sources)
        => new(sources.Module is null ? "" : JsonSerializer.Serialize(sources.Module),
            sources.Desktop is not null && sources.Module is { FollowDesktop: true } ? JsonSerializer.Serialize(sources.Desktop) : null,
            SpecificAccessors.SnapshotModule(sources));

    /// <summary>Remet le widget dans cet état ; les objets existants sont modifiés (pas remplacés), les observateurs sont prévenus.</summary>
    public void Restore(InspectorSources sources)
    {
        if (sources.Module is { } module && Appearance.Length > 0 && JsonSerializer.Deserialize<ModuleAppearance>(Appearance) is { } copy)
            module.RestoreFrom(copy);
        if (sources.Desktop is { } desktop && Desktop is { Length: > 0 } && JsonSerializer.Deserialize<ModuleAppearance>(Desktop) is { } desktopCopy)
            desktop.RestoreFrom(desktopCopy);
        SpecificAccessors.RestoreModule(sources, Specific);
    }
}

/// <summary>
/// Annuler / rétablir d'un widget : <see cref="Record"/> enregistre l'état d'AVANT une modification (une série de modifications de la même
/// propriété en moins de <see cref="CoalesceMilliseconds"/> ms, comme un curseur glissé, ne compte que pour une) ; <see cref="Undo"/> et
/// <see cref="Redo"/> restaurent l'état voulu. Repose sur <see cref="UndoHistory{T}"/>.
/// </summary>
public sealed class EditorHistory
{
    public const long CoalesceMilliseconds = 700;

    private readonly UndoHistory<EditorSnapshot> _history;
    private readonly Func<EditorSnapshot> _capture;
    private readonly Action<EditorSnapshot> _restore;
    private string? _lastKey;
    private long _lastTick = long.MinValue;

    public EditorHistory(Func<EditorSnapshot> capture, Action<EditorSnapshot> restore)
    {
        _history = new UndoHistory<EditorSnapshot>(100);
        _capture = capture;
        _restore = restore;
    }

    /// <summary>À appeler juste avant une modification. Avec une clé, les appels répétés pour la même clé sont regroupés.</summary>
    public void Record(string? coalesceKey = null)
    {
        var now = Environment.TickCount64;
        var merge = coalesceKey is not null && coalesceKey == _lastKey && now - _lastTick <= CoalesceMilliseconds && _history.CanUndo;
        _lastKey = coalesceKey;
        _lastTick = now;
        if (!merge) _history.Push(_capture());
    }

    public bool Undo() => Travel(current => _history.Undo(current));

    public bool Redo() => Travel(current => _history.Redo(current));

    private bool Travel(Func<EditorSnapshot, EditorSnapshot?> step)
    {
        var target = step(_capture());
        if (target is null) return false;
        _lastKey = null; // une modification juste après un retour en arrière est une nouvelle étape
        _restore(target);
        return true;
    }

    public void Clear()
    {
        _history.Clear();
        _lastKey = null;
    }
}
