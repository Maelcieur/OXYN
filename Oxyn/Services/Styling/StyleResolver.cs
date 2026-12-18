namespace Oxyn.Services.Styling;

/// <summary>D'où vient la valeur d'une propriété (pour afficher « thème » ou « modifié » et le bouton ↺ de l'inspecteur).</summary>
public enum StyleOrigin { Default, Theme, Module, Element }

/// <summary>
/// Résolution en cascade : valeur de l'élément, sinon celle du module, sinon celle du thème global, sinon le défaut du catalogue.
/// Chaque valeur lue est bornée par le catalogue (une valeur du mauvais type est ignorée, un nombre hors plage est ramené dans la plage).
/// </summary>
public sealed class StyleResolver
{
    private readonly StyleValues _theme;

    /// <param name="theme">Thème global (<c>AppConfig.Style</c>).</param>
    public StyleResolver(StyleValues theme) => _theme = theme;

    /// <summary>Valeur effective d'une propriété pour un élément d'un module (tous deux facultatifs).</summary>
    /// <param name="desktop">Module du bureau correspondant, pour un module de la Switch : s'il suit le bureau, ses styles sont ceux du bureau.</param>
    public T Get<T>(StyleProperty property, ModuleAppearance? module = null, string? elementKey = null, ModuleAppearance? desktop = null)
        => Convert<T>(Resolve(property, module, elementKey, desktop, out _));

    public T Get<T>(string key, ModuleAppearance? module = null, string? elementKey = null, ModuleAppearance? desktop = null)
        => Get<T>(StyleCatalog.Get(key), module, elementKey, desktop);

    public StyleOrigin Origin(StyleProperty property, ModuleAppearance? module = null, string? elementKey = null, ModuleAppearance? desktop = null)
    {
        Resolve(property, module, elementKey, desktop, out var origin);
        return origin;
    }

    public StyleOrigin Origin(string key, ModuleAppearance? module = null, string? elementKey = null, ModuleAppearance? desktop = null)
        => Origin(StyleCatalog.Get(key), module, elementKey, desktop);

    /// <summary>Vrai si la valeur a été modifiée à un niveau plus fin que le thème (module ou élément).</summary>
    public bool IsModified(string key, ModuleAppearance? module = null, string? elementKey = null, ModuleAppearance? desktop = null)
        => Origin(key, module, elementKey, desktop) is StyleOrigin.Module or StyleOrigin.Element;

    /// <summary>Style du module qui fait foi : celui du bureau pour un module de la Switch qui le suit.</summary>
    public static ModuleAppearance? Source(ModuleAppearance? module, ModuleAppearance? desktop)
        => module is { FollowDesktop: true } && desktop is not null ? desktop : module;

    private object Resolve(StyleProperty property, ModuleAppearance? module, string? elementKey, ModuleAppearance? desktop, out StyleOrigin origin)
    {
        var source = Source(module, desktop);
        if (source is not null && elementKey is not null
            && source.ElementStyles.TryGetValue(elementKey, out var element) && element is not null
            && property.TryNormalize(element.GetRaw(property.Key), out var fromElement))
        {
            origin = StyleOrigin.Element;
            return fromElement;
        }
        if (source?.Style is { } own && property.TryNormalize(own.GetRaw(property.Key), out var fromModule))
        {
            origin = StyleOrigin.Module;
            return fromModule;
        }
        if (property.TryNormalize(_theme.GetRaw(property.Key), out var fromTheme))
        {
            origin = StyleOrigin.Theme;
            return fromTheme;
        }
        // Écran qui suit le thème (alertes, barres, Switch) : la valeur du thème, tant que rien n'est modifié plus bas.
        if (property.Follows is { } followedKey && StyleCatalog.Find(followedKey) is { } followed
            && followed.TryNormalize(_theme.GetRaw(followedKey) ?? followed.Default, out var fromFollowed)
            && property.TryNormalize(fromFollowed, out var followedValue))
        {
            origin = StyleOrigin.Theme;
            return followedValue;
        }
        origin = StyleOrigin.Default;
        return property.Default;
    }

    private static T Convert<T>(object value)
    {
        if (value is T typed) return typed;
        if (value is double d)
        {
            if (typeof(T) == typeof(int)) return (T)(object)(int)Math.Round(d);
            if (typeof(T) == typeof(float)) return (T)(object)(float)d;
        }
        throw new InvalidCastException($"La valeur de style « {value} » ne peut pas être lue comme {typeof(T).Name}.");
    }
}
