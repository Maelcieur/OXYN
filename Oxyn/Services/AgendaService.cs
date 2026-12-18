using Oxyn.Infrastructure;

namespace Oxyn.Services;

/// <summary>
/// Agenda de OXYN : les événements, stockés dans agenda.json (dossier de données, OXYN_DATA_DIR respecté) et écrits de façon atomique.
/// Sans chemin, l'agenda reste en mémoire (modules affichés hors de l'application, tests). Chaque modification est enregistrée aussitôt
/// puis signalée par <see cref="Changed"/> ; les rappels (voir <see cref="CheckReminders"/>) sont marqués comme faits avant d'être affichés,
/// pour ne jamais les redonner après un redémarrage.
/// </summary>
public sealed class AgendaService
{
    private readonly string? _path;
    private readonly List<AgendaEvent> _events = new();
    private readonly object _lock = new();

    /// <summary>Agenda en mémoire seulement.</summary>
    public AgendaService() { }

    /// <summary>Agenda stocké dans <paramref name="path"/> ; chargé tout de suite (fichier absent : vide ; illisible : mis de côté puis vide).</summary>
    public AgendaService(string path)
    {
        _path = path;
        Load();
    }

    /// <summary>Levé après chaque modification (ajout, changement, suppression, rechargement), sur le fil qui l'a faite.</summary>
    public event Action? Changed;

    public string? FilePath => _path;

    /// <summary>Copie des événements, triés par début.</summary>
    public IReadOnlyList<AgendaEvent> Events
    {
        get
        {
            lock (_lock) return _events.OrderBy(e => e.Start).ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (_lock) return _events.Count;
        }
    }

    /// <summary>Relit agenda.json (sans effet en mémoire seule).</summary>
    public void Load()
    {
        if (_path is null) return;
        var data = JsonFile.Load(_path, () => new AgendaData());
        lock (_lock)
        {
            _events.Clear();
            foreach (var e in Sanitize(data)) _events.Add(e);
        }
        Changed?.Invoke();
    }

    /// <summary>Événements valides d'un fichier : identifiant manquant ou en double réparé, couleur et rappel ramenés à des valeurs connues.</summary>
    internal static IEnumerable<AgendaEvent> Sanitize(AgendaData? data)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in data?.Events ?? new List<AgendaEvent>())
        {
            if (e is null || e.Start == default) continue;
            if (string.IsNullOrWhiteSpace(e.Id) || !seen.Add(e.Id)) e.Id = NewId();
            seen.Add(e.Id);
            e.Title ??= "";
            e.Color = AgendaColors.Normalize(e.Color);
            if (e.AllDay) e.Start = e.Start.Date;
            if (e.End is { } end && end <= e.Start) e.End = null;
            if (e.ReminderMinutes is < 0) e.ReminderMinutes = null;
            if (string.IsNullOrWhiteSpace(e.Source)) e.Source = AgendaSources.Local;
            yield return e;
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private bool Save()
    {
        if (_path is null) return true;
        AgendaData data;
        lock (_lock) data = new AgendaData { Events = _events.Select(e => e.Clone()).ToList() };
        return JsonFile.Save(_path, data);
    }

    /// <summary>Ajoute un événement (identifiant créé s'il manque) et renvoie sa copie enregistrée.</summary>
    public AgendaEvent Add(AgendaEvent e)
    {
        var added = e.Clone();
        if (string.IsNullOrWhiteSpace(added.Id)) added.Id = NewId();
        lock (_lock)
        {
            while (_events.Any(x => x.Id == added.Id)) added.Id = NewId();
            _events.Add(added);
        }
        Save();
        Changed?.Invoke();
        return added.Clone();
    }

    /// <summary>Remplace l'événement de même identifiant ; faux s'il n'existe plus.</summary>
    public bool Update(AgendaEvent e)
    {
        lock (_lock)
        {
            var index = _events.FindIndex(x => x.Id == e.Id);
            if (index < 0 || _events[index].IsReadOnly) return false;   // un événement d'abonnement ne se modifie pas
            _events[index] = e.Clone();
        }
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Supprime un événement ; faux s'il n'existe pas ou s'il vient d'un abonnement (lecture seule : voir <see cref="RemoveSource"/>).</summary>
    public bool Remove(string id)
    {
        int removed;
        lock (_lock) removed = _events.RemoveAll(x => x.Id == id && !x.IsReadOnly);
        if (removed == 0) return false;
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Remplace tous les événements d'une source (abonnement) par <paramref name="incoming"/>. Un événement déjà connu (même <see cref="AgendaEvent.Uid"/>)
    /// garde son identifiant et son état de rappel s'il n'a pas bougé ; un événement nouveau ou déplacé dont l'heure de rappel est déjà passée est
    /// classé sans sonner (une première lecture ne doit pas déclencher une rafale de rappels). Renvoie le nombre d'événements.
    /// </summary>
    public int ReplaceSource(string source, IEnumerable<AgendaEvent> incoming, DateTime now)
    {
        int count;
        lock (_lock)
        {
            var previous = new Dictionary<string, AgendaEvent>(StringComparer.Ordinal);
            foreach (var old in _events.Where(x => x.Source == source && x.Uid is not null)) previous.TryAdd(old.Uid!, old);
            _events.RemoveAll(x => x.Source == source);
            var used = new HashSet<string>(_events.Select(x => x.Id), StringComparer.Ordinal);
            foreach (var item in incoming)
            {
                var e = item.Clone();
                e.Source = source;
                e.Color = AgendaColors.Normalize(e.Color);
                e.Title ??= "";
                previous.TryGetValue(e.Uid ?? "", out var before);
                var reminderAt = AgendaFormat.ReminderTime(e);
                e.Id = before is not null && !used.Contains(before.Id) ? before.Id : NewId();
                e.Notified = before is not null && before.Start == e.Start && before.ReminderMinutes == e.ReminderMinutes
                    ? before.Notified
                    : reminderAt is null || reminderAt <= now;
                used.Add(e.Id);
                _events.Add(e);
            }
            count = _events.Count(x => x.Source == source);
        }
        Save();
        Changed?.Invoke();
        return count;
    }

    /// <summary>Retire tous les événements d'une source (abonnement supprimé ou désactivé). Renvoie le nombre retiré.</summary>
    public int RemoveSource(string source)
    {
        int removed;
        lock (_lock) removed = _events.RemoveAll(x => x.Source == source);
        if (removed == 0) return 0;
        Save();
        Changed?.Invoke();
        return removed;
    }

    /// <summary>
    /// Copie unique d'un fichier .ics : un événement déjà importé (même <see cref="AgendaEvent.Uid"/>, d'un fichier importé) est mis à jour (titre,
    /// début, fin) sans toucher à sa couleur ni à son rappel, les autres sont ajoutés. Rien n'est supprimé. Renvoie (ajoutés, mis à jour).
    /// </summary>
    public (int Added, int Updated) ImportFile(string source, IEnumerable<AgendaEvent> incoming)
    {
        int added = 0, updated = 0;
        lock (_lock)
        {
            var known = new Dictionary<string, AgendaEvent>(StringComparer.Ordinal);
            foreach (var old in _events.Where(x => AgendaSources.IsFile(x.Source) && x.Uid is not null)) known.TryAdd(old.Uid!, old);
            foreach (var item in incoming)
            {
                if (string.IsNullOrEmpty(item.Uid)) continue;
                if (known.TryGetValue(item.Uid, out var existing))
                {
                    var moved = existing.Start != item.Start || existing.AllDay != item.AllDay;
                    existing.Title = item.Title;
                    existing.Start = item.Start;
                    existing.End = item.End;
                    existing.AllDay = item.AllDay;
                    existing.Source = source;
                    existing.SourceName = item.SourceName;
                    if (moved) existing.Notified = false;
                    updated++;
                    continue;
                }
                var e = item.Clone();
                e.Source = source;
                e.Id = NewId();
                e.Color = AgendaColors.Normalize(e.Color);
                known[item.Uid] = e;
                _events.Add(e);
                added++;
            }
        }
        if (added + updated > 0)
        {
            Save();
            Changed?.Invoke();
        }
        return (added, updated);
    }

    public AgendaEvent? Find(string? id)
    {
        if (id is null) return null;
        lock (_lock) return _events.FirstOrDefault(x => x.Id == id)?.Clone();
    }

    /// <summary>Événements d'un jour (voir <see cref="AgendaFormat.On"/>).</summary>
    public IReadOnlyList<AgendaEvent> On(DateTime day)
    {
        lock (_lock) return AgendaFormat.On(_events, day).Select(e => e.Clone()).ToList();
    }

    /// <summary>Prochains rendez-vous (voir <see cref="AgendaFormat.Upcoming"/>).</summary>
    public IReadOnlyList<AgendaEvent> Upcoming(DateTime now, int count)
    {
        lock (_lock) return AgendaFormat.Upcoming(_events, now, count).Select(e => e.Clone()).ToList();
    }

    /// <summary>
    /// Rappels à donner maintenant. Ceux à afficher ET ceux trop anciens sont marqués comme faits et enregistrés AVANT le retour :
    /// un plantage pendant l'affichage ne les fera pas revenir. Aucun rappel ne sonne deux fois.
    /// </summary>
    public IReadOnlyList<AgendaEvent> CheckReminders(DateTime now)
    {
        IReadOnlyList<AgendaEvent> show;
        lock (_lock)
        {
            var batch = AgendaFormat.DueReminders(_events, now);
            if (batch.IsEmpty) return Array.Empty<AgendaEvent>();
            foreach (var e in batch.Show.Concat(batch.Expired)) e.Notified = true;
            show = batch.Show.Select(e => e.Clone()).ToList();
        }
        Save();
        return show;
    }
}
