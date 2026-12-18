namespace Oxyn.Infrastructure;

/// <summary>
/// Exécution « fire and forget » sans erreur perdue : une exception d'une tâche lancée sans <c>await</c> (ou d'un
/// <c>async void</c>) est journalisée avec sa pile puis signalée à l'utilisateur par une bulle discrète, au lieu de
/// disparaître ou de faire tomber l'application.
/// <para>Usage : <c>SafeAsync.Run(() =&gt; RefreshAsync(), "rafraîchissement météo");</c> à la place de <c>_ = RefreshAsync();</c>,
/// ou <c>RefreshAsync().Forget("rafraîchissement météo");</c>. Dans un <c>async void</c> (gestionnaire d'évènement), envelopper
/// le corps : <c>SafeAsync.Run(async () =&gt; { ... }, "contexte")</c>, ou terminer le corps par un <c>try/catch</c> qui appelle
/// <see cref="Report"/>.</para>
/// </summary>
public static class SafeAsync
{
    private static readonly Dictionary<string, DateTime> LastNotice = new();
    private static readonly TimeSpan NoticeInterval = TimeSpan.FromMinutes(1);

    /// <summary>Appelé pour signaler l'erreur à l'utilisateur (message). Par défaut : bulle de la zone de notification ; remplaçable dans les tests.</summary>
    public static Action<string> Notify { get; set; } = message => TrayIconService.ShowNotice(message);

    /// <summary>Lance <paramref name="work"/> et rattrape toute erreur. Ne lève jamais.</summary>
    public static async void Run(Func<Task> work, string context, bool notifyUser = true)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            // annulation voulue : pas une erreur
        }
        catch (Exception ex)
        {
            Report(ex, context, notifyUser);
        }
    }

    /// <summary>Surveille une tâche déjà démarrée (voir <see cref="Run"/>).</summary>
    public static void Run(Task task, string context, bool notifyUser = true) => Run(() => task, context, notifyUser);

    /// <summary>Syntaxe courte : <c>uneTache.Forget("contexte")</c>.</summary>
    public static void Forget(this Task task, string context, bool notifyUser = true) => Run(task, context, notifyUser);

    /// <summary>Journalise l'erreur (avec la pile) et, au plus une fois par minute et par contexte, prévient l'utilisateur.</summary>
    public static void Report(Exception ex, string context, bool notifyUser = true)
    {
        Log.Error($"Erreur en arrière-plan : {context}", ex);
        if (!notifyUser) return;

        lock (LastNotice)
        {
            if (LastNotice.TryGetValue(context, out var last) && DateTime.Now - last < NoticeInterval) return;
            LastNotice[context] = DateTime.Now;
        }

        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            var message = $"Une opération a échoué ({context}). Détails dans le journal.";
            if (dispatcher is null || dispatcher.CheckAccess()) Notify(message);
            else dispatcher.BeginInvoke(new Action(() => Notify(message)));
        }
        catch (Exception notifyError)
        {
            Log.WarnOnce("safeasync-notify", "Notification d'erreur impossible", notifyError);
        }
    }
}
