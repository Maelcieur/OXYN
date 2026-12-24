using System.IO;
using Microsoft.Win32;

namespace Oxyn.Services;

/// <summary>
/// Démarrage d'OXYN avec Windows : valeur « OXYN » de la clé <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> (propre à
/// l'utilisateur, aucun droit administrateur). Même valeur que la tâche « Lancer OXYN au démarrage de Windows » de l'installateur :
/// les deux réglages restent d'accord.
/// </summary>
public sealed class StartupService
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "OXYN";

    /// <summary>Programme à lancer au démarrage (OXYN en cours).</summary>
    private readonly string _exePath = Environment.ProcessPath ?? "";

    /// <summary>Valeur écrite : le chemin entre guillemets (espaces dans le chemin).</summary>
    public static string Command(string exePath) => "\"" + exePath + "\"";

    /// <summary>Vrai si OXYN est inscrit au démarrage de Windows (quel que soit le programme visé : un déplacement est géré par <see cref="SetEnabled"/>).</summary>
    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                return key?.GetValue(ValueName) is string { Length: > 0 };
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                return false;
            }
        }
    }

    /// <summary>Inscrit ou retire OXYN du démarrage. Faux si le registre refuse (stratégie d'entreprise) ; ne lève pas d'exception.</summary>
    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                if (_exePath.Length == 0) return false;
                key.SetValue(ValueName, Command(_exePath), RegistryValueKind.String);
            }
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Infrastructure.Log.Warn("Démarrage avec Windows : clé du registre inaccessible", ex);
            return false;
        }
    }
}
