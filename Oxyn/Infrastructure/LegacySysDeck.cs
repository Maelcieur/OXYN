namespace Oxyn.Infrastructure;

/// <summary>
/// Tous les vestiges de l'ancien nom SysDeck (avant le renommage en OXYN, 19/11) qui servent encore à la migration :
/// dossier de données, variable d'environnement, plugins, tâche du pont de température, valeur de démarrage Windows,
/// dossiers de triches. À RETIRER APRÈS LA VERSION 3.0 : supprimer ce fichier puis les références (le compilateur les liste).
/// </summary>
internal static class LegacySysDeck
{
    /// <summary>Ancien dossier de données (%AppData%\SysDeck), déplacé vers %AppData%\Oxyn au premier lancement.</summary>
    public const string DataFolderName = "SysDeck";

    /// <summary>Ancienne variable d'environnement qui redirigeait le dossier de données.</summary>
    public const string DataDirEnvVar = "SYSDECK_DATA_DIR";

    /// <summary>Anciens préfixes des variables d'environnement des plugins (SYSDECK_PLUGIN_PORT, SYSDECK_PLUGIN_UUID…).</summary>
    public const string EnvPrefix = "SYSDECK_";

    public const string PluginPortEnvVar = "SYSDECK_PLUGIN_PORT";
    public const string PluginUuidEnvVar = "SYSDECK_PLUGIN_UUID";

    /// <summary>Ancien sujet GitHub des plugins (toujours cherché dans le catalogue).</summary>
    public const string PluginTopic = "sysdeck-plugin";

    /// <summary>Ancienne extension des paquets de plugins.</summary>
    public const string PluginExtension = ".sysdeckplugin";

    /// <summary>Ancien préfixe des dossiers de codes de triche (remplacés à la réinstallation des codes).</summary>
    public const string CheatFolderPrefix = "SysDeck - ";

    /// <summary>Ancien fichier du pont de température (la tâche d'avant le renommage tourne encore tant que l'installateur n'a pas recréé la sienne).</summary>
    public const string BridgeFile = @"C:\ProgramData\SysDeck\cputemp.txt";

    /// <summary>Ancienne tâche planifiée du pont de température.</summary>
    public const string BridgeTaskName = "SysDeck-CpuTempBridge";

    /// <summary>Ancienne valeur de démarrage Windows (HKCU\...\Run), supprimée quand le démarrage est réglé.</summary>
    public const string StartupValueName = "SysDeck";
}
