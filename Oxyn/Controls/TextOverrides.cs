using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Oxyn.Services;

namespace Oxyn.Controls;

/// <summary>
/// Remplace le texte ou la couleur d'un TextBlock en mémorisant l'original, pour pouvoir y revenir
/// dès que le réglage est effacé (même principe que <see cref="FontScaler"/> pour les tailles).
/// </summary>
public static class TextOverrides
{
    private static readonly DependencyProperty OriginalTextProperty = DependencyProperty.RegisterAttached(
        "OriginalText", typeof(string), typeof(TextOverrides), new PropertyMetadata(null));

    private static readonly DependencyProperty OriginalForegroundProperty = DependencyProperty.RegisterAttached(
        "OriginalForeground", typeof(object), typeof(TextOverrides), new PropertyMetadata(null));

    public static void ApplyText(TextBlock text, string? replacement)
    {
        var original = (string?)text.GetValue(OriginalTextProperty);
        if (!string.IsNullOrEmpty(replacement))
        {
            if (original is null) text.SetValue(OriginalTextProperty, text.Text);
            text.Text = replacement;
        }
        else if (original is not null)
        {
            text.Text = original;
            text.ClearValue(OriginalTextProperty);
        }
    }

    // ---------- Majuscules (WPF n'a pas de transformation de casse : le texte lui-même est converti) ----------

    private static readonly DependencyProperty UppercaseProperty = DependencyProperty.RegisterAttached(
        "Uppercase", typeof(bool), typeof(TextOverrides), new PropertyMetadata(false));

    /// <summary>Texte d'avant la mise en majuscules (pour y revenir quand le réglage est effacé).</summary>
    private static readonly DependencyProperty MixedCaseTextProperty = DependencyProperty.RegisterAttached(
        "MixedCaseText", typeof(string), typeof(TextOverrides), new PropertyMetadata(null));

    private static readonly DependencyProperty CaseGuardProperty = DependencyProperty.RegisterAttached(
        "CaseGuard", typeof(bool), typeof(TextOverrides), new PropertyMetadata(false));

    /// <summary>
    /// Met le texte en majuscules (puis à chaque changement de sa valeur) ou lui rend sa casse d'origine. Un texte dont la valeur vient d'une
    /// liaison de données (lignes de listes) n'est pas touché : écraser sa valeur couperait la liaison.
    /// </summary>
    public static void ApplyUppercase(TextBlock text, bool upper)
    {
        var active = (bool)text.GetValue(UppercaseProperty);
        if (upper == active) return;
        text.SetValue(UppercaseProperty, upper);

        var descriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        if (upper)
        {
            // Texte lié, ou composé de plusieurs morceaux mis en forme : le remplacer perdrait la liaison ou la mise en forme.
            if (BindingOperations.IsDataBound(text, TextBlock.TextProperty) || text.Inlines.Any(i => i is not Run))
            {
                text.SetValue(UppercaseProperty, false);
                return;
            }
            descriptor.AddValueChanged(text, OnTextChanged);
            Convert(text);
        }
        else
        {
            descriptor.RemoveValueChanged(text, OnTextChanged);
            if (text.GetValue(MixedCaseTextProperty) is string mixed && text.Text == mixed.ToUpperInvariant()) text.Text = mixed;
            text.ClearValue(MixedCaseTextProperty);
        }
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock text) Convert(text);
    }

    private static void Convert(TextBlock text)
    {
        if ((bool)text.GetValue(CaseGuardProperty)) return;
        var current = text.Text ?? "";
        var upper = current.ToUpperInvariant();
        if (upper == current) return;
        text.SetValue(MixedCaseTextProperty, current);
        text.SetValue(CaseGuardProperty, true);
        try { text.Text = upper; }
        finally { text.SetValue(CaseGuardProperty, false); }
    }

    public static void ApplyColor(TextBlock text, string? hex)
    {
        var original = text.GetValue(OriginalForegroundProperty);
        if (!string.IsNullOrEmpty(hex))
        {
            // La valeur locale d'origine (souvent absente : couleur venue du style) est gardée telle quelle.
            if (original is null) text.SetValue(OriginalForegroundProperty, text.ReadLocalValue(TextBlock.ForegroundProperty));
            var brush = new SolidColorBrush(ThemeService.Parse(hex, Colors.White));
            brush.Freeze();
            text.Foreground = brush;
        }
        else if (original is not null)
        {
            if (original == DependencyProperty.UnsetValue) text.ClearValue(TextBlock.ForegroundProperty);
            else text.SetValue(TextBlock.ForegroundProperty, original);
            text.ClearValue(OriginalForegroundProperty);
        }
    }
}
