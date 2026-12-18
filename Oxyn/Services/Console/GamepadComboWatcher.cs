namespace Oxyn.Services.ConsoleMode;

/// <summary>
/// Combinaisons de la manette qui lancent le mode console depuis le PC (manettes Xbox, Switch Pro / Joy-Con, DualShock 4 /
/// DualSense : − ou Share = View, + ou Options = Menu, L / R = LB / RB, ZL / ZR ou L2 / R2 = gâchettes). Définitions seulement :
/// la surveillance (20 fois par seconde) est faite par le service unique de manettes, <c>GamepadService</c> (évènements
/// <c>ComboTriggered</c> et <c>VolumeStep</c>).
/// </summary>
public static class GamepadComboWatcher
{
    private const ushort BtnStart = 0x0010, BtnBack = 0x0020, BtnLb = 0x0100, BtnRb = 0x0200;

    /// <summary>Combinaisons proposées dans les Paramètres (identifiant, libellé).</summary>
    public static readonly IReadOnlyList<(string Id, string Label)> Combos = new[]
    {
        ("ViewMenu", "View ⧉ + Menu ≡ (les deux petits boutons du centre)"),
        ("LbRbMenu", "LB + RB + Menu ≡"),
        ("LbRbView", "LB + RB + View ⧉"),
        ("Off", "Désactivée"),
    };

    /// <summary>Masque de boutons XInput d'une combinaison (0 = désactivée).</summary>
    public static ushort MaskOf(string? id) => id switch
    {
        "ViewMenu" => BtnBack | BtnStart,
        "LbRbMenu" => BtnLb | BtnRb | BtnStart,
        "LbRbView" => BtnLb | BtnRb | BtnBack,
        _ => 0,
    };
}
