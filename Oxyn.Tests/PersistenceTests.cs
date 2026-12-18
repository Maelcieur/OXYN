using System.IO;
using Oxyn.Infrastructure;
using Oxyn.Services;
using Xunit;

namespace Oxyn.Tests;

/// <summary>Planificateur de sauvegarde de ConfigStore, écriture atomique, journal, SafeAsync, SettingsCopier.</summary>
[Collection("ConfigFile")]
public sealed class PersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "OxynPersist-" + Guid.NewGuid().ToString("N"));
    private readonly TimeSpan _saveDelay = ConfigStore.SaveDelay;
    private readonly TimeSpan _retryDelay = ConfigStore.RetryDelay;

    public PersistenceTests()
    {
        Directory.CreateDirectory(_root);
        Clean();
    }

    public void Dispose()
    {
        ConfigStore.SaveDelay = _saveDelay;
        ConfigStore.RetryDelay = _retryDelay;
        Clean();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { /* dossier temporaire */ }
    }

    private static void Clean()
    {
        foreach (var file in Directory.GetFiles(AppPaths.DataDir, "config*"))
            try { File.Delete(file); } catch (IOException) { /* au mieux */ }
    }

    private static bool WaitFor(Func<bool> condition, int ms = 3000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            if (condition()) return true;
            Thread.Sleep(20);
        }
        return condition();
    }

    [Fact]
    public void SaveNow_EcritImmediatement_EtRenvoieVrai()
    {
        var store = new ConfigStore();
        var config = store.Load();
        config.DockIconSize = 77;

        Assert.True(store.SaveNow());
        Assert.False(store.LastSaveFailed);
        Assert.Contains("77", File.ReadAllText(AppPaths.ConfigFile));
    }

    [Fact]
    public void RequestSave_RegroupeLesRafales_EnUneEcriture()
    {
        ConfigStore.SaveDelay = TimeSpan.FromMilliseconds(150);
        var store = new ConfigStore();
        var config = store.Load();
        File.Delete(AppPaths.ConfigFile);

        for (var i = 1; i <= 20; i++) { config.DockIconSize = 50 + i; store.RequestSave(); }
        Assert.True(store.HasPendingSave);
        Assert.False(File.Exists(AppPaths.ConfigFile));                       // différé

        Assert.True(WaitFor(() => File.Exists(AppPaths.ConfigFile)));
        Assert.True(WaitFor(() => !store.HasPendingSave));
        Assert.Contains("70", File.ReadAllText(AppPaths.ConfigFile));          // dernière valeur de la rafale
    }

    [Fact]
    public void SaveNow_AnnuleLaSauvegardeDifferee()
    {
        ConfigStore.SaveDelay = TimeSpan.FromMilliseconds(100);
        var store = new ConfigStore();
        store.Load();
        store.RequestSave();
        Assert.True(store.SaveNow());
        Assert.False(store.HasPendingSave);
    }

    [Fact]
    public void EchecDEcriture_LeveSaveFailed_PuisNouvelEssaiReussit()
    {
        ConfigStore.RetryDelay = TimeSpan.FromMilliseconds(100);
        var store = new ConfigStore();
        var config = store.Load();
        config.DockIconSize = 88;
        var failures = 0;
        store.SaveFailed += () => Interlocked.Increment(ref failures);
        var global = 0;
        void OnAny() => Interlocked.Increment(ref global);
        ConfigStore.AnySaveFailed += OnAny;
        try
        {
            // Fichier verrouillé en lecture/écriture : le remplacement échoue.
            using (new FileStream(AppPaths.ConfigFile, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.False(store.SaveNow());
                Assert.True(store.LastSaveFailed);
                Assert.Equal(1, failures);
                Assert.True(global >= 1);
            }

            // Verrou levé : le nouvel essai automatique écrit.
            Assert.True(WaitFor(() => !store.LastSaveFailed));
            Assert.Contains("88", File.ReadAllText(AppPaths.ConfigFile));
            Assert.Equal(1, failures);                                          // signalé une seule fois par série
        }
        finally { ConfigStore.AnySaveFailed -= OnAny; }
    }

    [Fact]
    public void SaveNow_ConcurrentDepuisPlusieursFils_NeCorrompPasLeFichier()
    {
        var store = new ConfigStore();
        var config = store.Load();
        Parallel.For(0, 40, _ => store.SaveNow());
        Assert.False(store.LastSaveFailed);
        var again = new ConfigStore().Load();
        Assert.Equal(config.DockIconSize, again.DockIconSize);
        Assert.Empty(Directory.GetFiles(AppPaths.DataDir, "config.corrupt-*"));
    }

    // ---------- AtomicFile ----------

    [Fact]
    public void AtomicFile_Ecrit_RemplaceEtNeLaissePasDeTemporaire()
    {
        var path = Path.Combine(_root, "a", "b.txt");
        AtomicFile.WriteAllText(path, "un");
        AtomicFile.WriteAllText(path, "deux é");
        Assert.Equal("deux é", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void AtomicFile_EchecEnCoursDEcriture_GardeLAncienContenu_EtSupprimeLeTemporaire()
    {
        var path = Path.Combine(_root, "c.txt");
        AtomicFile.WriteAllText(path, "ancien");
        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(path, s => { s.WriteByte(1); throw new InvalidOperationException(); }));
        Assert.Equal("ancien", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    // ---------- SafeAsync ----------

    [Fact]
    public void SafeAsync_ErreurRattrapee_EtSignalee()
    {
        var previous = SafeAsync.Notify;
        string? message = null;
        SafeAsync.Notify = m => message = m;
        try
        {
            SafeAsync.Run(async () => { await Task.Yield(); throw new InvalidOperationException("boum"); }, "test-safeasync-" + Guid.NewGuid());
            Assert.True(WaitFor(() => message is not null));
            Assert.Contains("test-safeasync", message);
        }
        finally { SafeAsync.Notify = previous; }
    }

    [Fact]
    public void SafeAsync_Annulation_NEstPasUneErreur()
    {
        var previous = SafeAsync.Notify;
        var notified = false;
        SafeAsync.Notify = _ => notified = true;
        try
        {
            SafeAsync.Run(async () => { await Task.Yield(); throw new OperationCanceledException(); }, "annulation");
            Thread.Sleep(200);
            Assert.False(notified);
        }
        finally { SafeAsync.Notify = previous; }
    }

    // ---------- SettingsCopier ----------

    [Fact]
    public void SettingsCopier_NotificationDesCollectionsRemplacees_EstDisponible()
    {
        Assert.True(SettingsCopier.CanNotify);   // échoue si ObservableSettings.Raise est renommée ou change de signature
    }

    // ---------- Log ----------

    [Fact]
    public void Log_LesLignesSontEcritesApresFlush()
    {
        var marker = "marqueur-" + Guid.NewGuid().ToString("N");
        Log.Info(marker);
        Log.Flush();
        var path = Path.Combine(AppPaths.LogDir, "oxyn.log");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        Assert.Contains(marker, reader.ReadToEnd());
    }
}
