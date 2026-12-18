using System.IO;
using Microsoft.Win32;
using Oxyn.Infrastructure;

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

    private readonly string _runKeyPath;
    private readonly string _exePath;

    /// <param name="runKeyPath">Clé « Run » (celle de Windows par défaut ; une clé de test dans les tests).</param>
    /// <param name="exePath">Programme à lancer (OXYN en cours par défaut).</param>
    public StartupService(string runKeyPath = RunKeyPath, string? exePath = null)
    {
        _runKeyPath = runKeyPath;
        _exePath = exePath ?? Environment.ProcessPath ?? "";
    }

    /// <summary>Valeur écrite : le chemin entre guillemets (espaces dans le chemin).</summary>
    public static string Command(string exePath) => "\"" + exePath + "\"";

    /// <summary>Vrai si OXYN est inscrit au démarrage de Windows (quel que soit le programme visé : un déplacement est géré par <see cref="SetEnabled"/>).</summary>
    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath);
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
            using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                if (_exePath.Length == 0) return false;
                key.SetValue(ValueName, Command(_exePath), RegistryValueKind.String);
            }
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            key.DeleteValue(LegacySysDeck.StartupValueName, throwOnMissingValue: false);   // ancien nom (SysDeck)
            return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Infrastructure.Log.Warn("Démarrage avec Windows : clé du registre inaccessible", ex);
            return false;
        }
    }
}
