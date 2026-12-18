using Oxyn.Services;

namespace Oxyn.Controls.Editor;

/// <summary>
/// « Apparence propre à la Switch » d'un module (inverse de <see cref="ModuleAppearance.FollowDesktop"/>) : décochée, les styles du module viennent
/// du bureau ; cochée, il a les siens. Ses positions et tailles restent toujours propres à la Switch.
/// </summary>
public static class SwitchLook
{
    /// <summary>
    /// Règle l'apparence propre. Cochée : si le module de la Switch n'a encore aucun style à lui, il reçoit une copie de ceux du bureau (c'est le
    /// cas la première fois) ; sinon il garde les siens. Décochée : il suit le bureau (ses styles propres sont conservés pour plus tard).
    /// Renvoie vrai si les styles du bureau ont été copiés.
    /// </summary>
    public static bool SetOwn(ModuleAppearance switchModule, ModuleAppearance desktop, bool own)
    {
        if (!own)
        {
            switchModule.FollowDesktop = true;
            return false;
        }

        var copied = false;
        if (switchModule.Style.Count == 0 && switchModule.ElementStyles.Count == 0)
        {
            switchModule.Style.CopyFrom(desktop.Style);
            foreach (var (key, values) in desktop.ElementStyles)
                if (values is not null) switchModule.ElementStyles[key] = values.Clone();
            switchModule.NotifyElementStylesChanged();
            copied = true;
        }
        switchModule.FollowDesktop = false;
        return copied;
    }
}
